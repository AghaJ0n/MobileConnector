using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal sealed class GitHubUpdateController : IDisposable
{
    private const string StableUrl = "https://raw.githubusercontent.com/AghaJ0n/MobileConnector-Releases/main/stable.json";
    private const string StateFileName = "components.json";
    private const string BrokerService = "MobileConnectorDriverBroker";

    private static readonly HashSet<string> AllowedIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "core", "runtime", "scrcpy", "driverbank"
    };
    private static readonly ConditionalWeakTable<Form, GitHubUpdateController> Instances = new();
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly Form _form;
    private readonly CancellationTokenSource _lifetime = new();
    private LinkLabel? _link;
    private bool _checking;

    private GitHubUpdateController(Form form)
    {
        _form = form;
        _form.Shown += OnShown;
        _form.FormClosed += (_, _) => Dispose();
    }

    public static void Attach(Form form)
    {
        if (Instances.TryGetValue(form, out _)) return;
        Instances.Add(form, new GitHubUpdateController(form));
    }

    private async void OnShown(object? sender, EventArgs e)
    {
        InstallLink();
        try
        {
            await Task.Delay(2500, _lifetime.Token);
            await CheckAsync(showUpToDate: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }

    private void InstallLink()
    {
        if (_link is not null || _form.IsDisposed) return;
        LinkLabel? advanced = AllControls(_form).OfType<LinkLabel>()
            .FirstOrDefault(x => x.Text.Contains("حالت پیشرفته", StringComparison.OrdinalIgnoreCase));
        if (advanced?.Parent is not TableLayoutPanel footer) return;

        footer.SuspendLayout();
        try
        {
            footer.ColumnCount = 4;
            footer.ColumnStyles.Clear();
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15));
            footer.SetColumn(advanced, 3);

            _link = new LinkLabel
            {
                Dock = DockStyle.Fill,
                Text = "بررسی آپدیت",
                TextAlign = ContentAlignment.MiddleCenter,
                LinkColor = Color.FromArgb(37, 99, 235),
                ActiveLinkColor = Color.FromArgb(29, 78, 216),
                VisitedLinkColor = Color.FromArgb(37, 99, 235),
                LinkBehavior = LinkBehavior.NeverUnderline,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                RightToLeft = RightToLeft.Yes,
                Cursor = Cursors.Hand
            };
            _link.LinkClicked += async (_, _) => await CheckAsync(showUpToDate: true);
            footer.Controls.Add(_link, 2, 0);
        }
        finally { footer.ResumeLayout(true); }
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control nested in AllControls(child)) yield return nested;
        }
    }

    private async Task CheckAsync(bool showUpToDate)
    {
        if (_checking || _form.IsDisposed || !_form.Visible) return;
        _checking = true;
        if (_link is not null) { _link.Text = "در حال بررسی…"; _link.Enabled = false; }

        try
        {
            StableManifest stable = await FetchStableAsync(_lifetime.Token);
            Version current = ParseVersion(Application.ProductVersion);
            Version latest = ParseVersion(stable.Version);
            if (latest <= current)
            {
                if (showUpToDate)
                    AppDialog.Show(_form, "به‌روزرسانی", $"نسخه {current} روی سیستم نصب است و فعلاً نسخه جدیدتری منتشر نشده.", AppDialogKind.Information, "باشه");
                return;
            }

            IncrementalPlan? plan = await TryBuildPlanAsync(stable, _lifetime.Token);
            if (plan is not null && plan.Changed.Count > 0)
            {
                long bytes = plan.Changed.Sum(x => Math.Max(0, x.Size));
                DialogResult answer = AppDialog.Show(
                    _form,
                    "آپدیت افزایشی آماده است",
                    $"MobileConnector {stable.Version} آماده است.\nفقط {plan.Changed.Count} بخش تغییرکرده دانلود می‌شود ({FormatBytes(bytes)}).\nهر بسته قبل از نصب با SHA-256 بررسی می‌شود." + Notes(stable.Notes),
                    AppDialogKind.Information,
                    "دانلود و نصب",
                    "بعداً",
                    DialogResult.OK,
                    DialogResult.Cancel);
                if (answer == DialogResult.OK) await ApplyIncrementalAsync(plan, _lifetime.Token);
                return;
            }

            DialogResult full = AppDialog.Show(
                _form,
                "نسخه جدید آماده است",
                $"MobileConnector {stable.Version} آماده است.\nبرای این ارتقا یک بار Setup کامل دانلود می‌شود؛ بعد از مهاجرت، نسخه‌های بعدی فقط اجزای تغییرکرده را می‌گیرند.\nSHA-256 فایل قبل از اجرا بررسی می‌شود." + Notes(stable.Notes),
                AppDialogKind.Information,
                "دانلود و نصب",
                "بعداً",
                DialogResult.OK,
                DialogResult.Cancel);
            if (full != DialogResult.OK) return;
            string setup = await DownloadSetupAsync(stable, _lifetime.Token);
            LaunchSetup(setup);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (showUpToDate)
                AppDialog.Show(_form, "به‌روزرسانی انجام نشد", Friendly(ex.Message), AppDialogKind.Error, "باشه");
        }
        finally
        {
            _checking = false;
            if (_link is not null && !_link.IsDisposed) { _link.Text = "بررسی آپدیت"; _link.Enabled = true; }
        }
    }

    private async Task<StableManifest> FetchStableAsync(CancellationToken token)
    {
        using HttpResponseMessage response = await Http.GetAsync(StableUrl, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(token);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        JsonElement root = doc.RootElement;

        string version = Required(root, "version");
        string downloadUrl = Required(root, "downloadUrl");
        string sha256 = Required(root, "sha256").ToLowerInvariant();
        string? notes = Optional(root, "notes");
        string? incremental = Optional(root, "incrementalManifestUrl");
        _ = ParseVersion(version);
        ValidateUrl(downloadUrl);
        ValidateHash(sha256);
        if (!string.IsNullOrWhiteSpace(incremental)) ValidateUrl(incremental);
        return new StableManifest(version, downloadUrl, sha256, notes, incremental);
    }

    private async Task<IncrementalPlan?> TryBuildPlanAsync(StableManifest stable, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(stable.IncrementalManifestUrl)) return null;
        Dictionary<string, string>? installed = ReadInstalledState();
        if (installed is null) return null;

        try
        {
            IncrementalManifest manifest = await FetchIncrementalAsync(stable.IncrementalManifestUrl, token);
            if (ParseVersion(manifest.Version) != ParseVersion(stable.Version)) return null;
            List<UpdateComponent> changed = manifest.Components
                .Where(c => !installed.TryGetValue(c.Id, out string? value) || !value.Equals(c.ContentHash, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return new IncrementalPlan(stable.Version, manifest.Components, changed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    private async Task<IncrementalManifest> FetchIncrementalAsync(string url, CancellationToken token)
    {
        ValidateUrl(url);
        using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(token);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        JsonElement root = doc.RootElement;
        string version = Required(root, "version");
        _ = ParseVersion(version);
        if (!root.TryGetProperty("components", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("فهرست اجزای Update معتبر نیست.");

        var components = new List<UpdateComponent>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement node in list.EnumerateArray())
        {
            string id = Required(node, "id").ToLowerInvariant();
            string contentHash = Required(node, "contentHash").ToLowerInvariant();
            string packageUrl = Required(node, "packageUrl");
            string packageHash = Required(node, "packageSha256").ToLowerInvariant();
            long size = node.TryGetProperty("size", out JsonElement s) && s.TryGetInt64(out long n) ? n : 0;
            if (!AllowedIds.Contains(id) || !seen.Add(id)) throw new InvalidDataException("شناسه component معتبر نیست.");
            ValidateHash(contentHash); ValidateHash(packageHash); ValidateUrl(packageUrl);
            components.Add(new UpdateComponent(id, contentHash, packageUrl, packageHash, Math.Max(0, size)));
        }
        if (!AllowedIds.All(seen.Contains)) throw new InvalidDataException("manifest افزایشی همه اجزای لازم را ندارد.");
        return new IncrementalManifest(version, components);
    }

    private static Dictionary<string, string>? ReadInstalledState()
    {
        string path = Path.Combine(AppContext.BaseDirectory, StateFileName);
        if (!File.Exists(path)) return null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("components", out JsonElement node) || node.ValueKind != JsonValueKind.Object) return null;
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in node.EnumerateObject())
            {
                if (AllowedIds.Contains(property.Name) && property.Value.ValueKind == JsonValueKind.String)
                {
                    string? hash = property.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(hash) && IsHash(hash)) result[property.Name] = hash.ToLowerInvariant();
                }
            }
            return result.Count > 0 ? result : null;
        }
        catch { return null; }
    }

    private async Task ApplyIncrementalAsync(IncrementalPlan plan, CancellationToken token)
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MobileConnector", "Updates", $"incremental-{plan.Version}-{Guid.NewGuid():N}");
        string payload = Path.Combine(root, "payload");
        string downloads = Path.Combine(root, "downloads");
        Directory.CreateDirectory(payload); Directory.CreateDirectory(downloads);

        using Form progress = Progress($"در حال دریافت نسخه {plan.Version}…", $"فقط {FormatBytes(plan.Changed.Sum(x => x.Size))} دانلود می‌شود.");
        progress.Show(_form); progress.Refresh();
        try
        {
            foreach (UpdateComponent component in plan.Changed)
            {
                string zip = Path.Combine(downloads, component.Id + ".zip");
                await DownloadVerifiedAsync(component.PackageUrl, component.PackageSha256, zip, token);
                ExtractSafe(zip, payload);
            }
            WriteState(payload, plan);
            LaunchApplier(root, payload);
        }
        finally { if (!progress.IsDisposed) progress.Close(); }
    }

    private static void ExtractSafe(string zipPath, string payload)
    {
        string allowed = Path.GetFullPath(payload).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(relative)) continue;
            if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Any(x => x is ".." or ".")) throw new InvalidDataException("مسیر داخل بسته Update امن نیست.");
            string destination = Path.GetFullPath(Path.Combine(payload, relative));
            if (!destination.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("مسیر Update نامعتبر است.");
            if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(destination); continue; }
            if (File.Exists(destination)) throw new InvalidDataException("دو component یک فایل مشترک دارند.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, false);
        }
    }

    private static void WriteState(string payload, IncrementalPlan plan)
    {
        Dictionary<string, string> components = plan.All.ToDictionary(x => x.Id, x => x.ContentHash, StringComparer.OrdinalIgnoreCase);
        string json = JsonSerializer.Serialize(new { schema = 1, version = plan.Version, components }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(payload, StateFileName), json, new UTF8Encoding(false));
    }

    private void LaunchApplier(string root, string payload)
    {
        string script = Path.Combine(root, "apply-update.ps1");
        File.WriteAllText(script, ApplyScript, new UTF8Encoding(true));
        var psi = new ProcessStartInfo { FileName = "powershell.exe", UseShellExecute = true, Verb = "runas", WorkingDirectory = root, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (string arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-AppDir", Path.GetFullPath(AppContext.BaseDirectory), "-PayloadDir", Path.GetFullPath(payload), "-SourcePid", Environment.ProcessId.ToString(), "-ServiceName", BrokerService })
            psi.ArgumentList.Add(arg);
        if (Process.Start(psi) is null) throw new InvalidOperationException("اجرای Update Host ممکن نشد.");
        _form.BeginInvoke(new Action(Application.Exit));
    }

    private async Task<string> DownloadSetupAsync(StableManifest stable, CancellationToken token)
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MobileConnector", "Updates");
        Directory.CreateDirectory(folder);
        string final = Path.Combine(folder, $"MobileConnector-Setup-v{stable.Version}.exe");
        string temp = final + ".download";
        using Form progress = Progress($"در حال دانلود MobileConnector {stable.Version}…", "این ارتقا یک‌بار Setup کامل است؛ SHA-256 قبل از اجرا بررسی می‌شود.");
        progress.Show(_form); progress.Refresh();
        try
        {
            await DownloadVerifiedAsync(stable.DownloadUrl, stable.Sha256, temp, token);
            File.Move(temp, final, true);
            return final;
        }
        finally { TryDelete(temp); if (!progress.IsDisposed) progress.Close(); }
    }

    private static async Task DownloadVerifiedAsync(string url, string expectedHash, string path, CancellationToken token)
    {
        ValidateUrl(url); ValidateHash(expectedHash); TryDelete(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using Stream source = await response.Content.ReadAsStreamAsync(token);
        await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true)) await source.CopyToAsync(target, token);
        string actual = await ShaAsync(path, token);
        if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase)) { TryDelete(path); throw new InvalidDataException("SHA-256 فایل دانلودشده معتبر نیست؛ نصب متوقف شد."); }
    }

    private Form Progress(string title, string detail)
    {
        var form = new Form { Text = "MobileConnector | به‌روزرسانی", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(560, 176), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ControlBox = false, ShowInTaskbar = false, BackColor = Color.White, Font = new Font("Segoe UI", 10f), RightToLeft = RightToLeft.Yes };
        try { form.Icon = _form.Icon; } catch { }
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(28, 22, 28, 22) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = title, ForeColor = Color.FromArgb(20, 32, 49), Font = new Font("Segoe UI", 12f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight }, 0, 0);
        layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = detail, ForeColor = Color.FromArgb(103, 116, 135), TextAlign = ContentAlignment.MiddleRight }, 0, 1);
        layout.Controls.Add(new ProgressBar { Dock = DockStyle.Top, Height = 20, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25 }, 0, 2);
        form.Controls.Add(layout); return form;
    }

    private void LaunchSetup(string setup)
    {
        var psi = new ProcessStartInfo { FileName = setup, Arguments = "/SILENT /CLOSEAPPLICATIONS", UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(setup)! };
        if (Process.Start(psi) is null) throw new InvalidOperationException("اجرای Setup ممکن نشد.");
        _form.BeginInvoke(new Action(Application.Exit));
    }

    private static string Required(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement node) || node.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(node.GetString())) throw new InvalidDataException($"فیلد {name} در manifest معتبر نیست.");
        return node.GetString()!;
    }
    private static string? Optional(JsonElement root, string name) => root.TryGetProperty(name, out JsonElement node) && node.ValueKind == JsonValueKind.String ? node.GetString() : null;
    private static Version ParseVersion(string value) => Version.TryParse(value.Split(new[] { '+', '-' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim(), out Version? v) ? v : throw new InvalidDataException("نسخه Update معتبر نیست.");
    private static bool IsHash(string value) => value.Trim().Length == 64 && value.Trim().All(Uri.IsHexDigit);
    private static void ValidateHash(string value) { if (!IsHash(value)) throw new InvalidDataException("SHA-256 معتبر نیست."); }
    private static void ValidateUrl(string value) { if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || !(uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("githubusercontent.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("آدرس Update معتبر نیست."); }
    private static string Notes(string? notes) => string.IsNullOrWhiteSpace(notes) ? string.Empty : "\n\n" + notes;
    private static string Friendly(string? message) => string.IsNullOrWhiteSpace(message) ? "جزئیات بیشتری دریافت نشد." : message.Replace("\r", " ").Replace("\n", " ").Trim();
    private static string FormatBytes(long bytes) { double n = Math.Max(0, bytes); string[] u = { "B", "KB", "MB", "GB" }; int i = 0; while (n >= 1024 && i < u.Length - 1) { n /= 1024; i++; } return $"{n:0.#} {u[i]}"; }
    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static async Task<string> ShaAsync(string path, CancellationToken token) { await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true); using var sha = SHA256.Create(); return Convert.ToHexString(await sha.ComputeHashAsync(stream, token)).ToLowerInvariant(); }
    private static HttpClient CreateHttpClient() { var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) }; client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileConnector-Updater/2.0"); return client; }

    public void Dispose() { _lifetime.Cancel(); _lifetime.Dispose(); }

    private sealed record StableManifest(string Version, string DownloadUrl, string Sha256, string? Notes, string? IncrementalManifestUrl);
    private sealed record IncrementalManifest(string Version, IReadOnlyList<UpdateComponent> Components);
    private sealed record UpdateComponent(string Id, string ContentHash, string PackageUrl, string PackageSha256, long Size);
    private sealed record IncrementalPlan(string Version, IReadOnlyList<UpdateComponent> All, IReadOnlyList<UpdateComponent> Changed);

    private const string ApplyScript = @"
param([string]$AppDir,[string]$PayloadDir,[int]$SourcePid,[string]$ServiceName)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PayloadDir
$backup=Join-Path $root 'backup'
New-Item -ItemType Directory -Force -Path $backup | Out-Null
$created=New-Object System.Collections.Generic.List[string]
function Rel([string]$base,[string]$full){$b=[IO.Path]::GetFullPath($base).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar;$f=[IO.Path]::GetFullPath($full);if(-not $f.StartsWith($b,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe path'};return $f.Substring($b.Length)}
try{
  try{Wait-Process -Id $SourcePid -ErrorAction SilentlyContinue}catch{}
  try{$s=Get-Service -Name $ServiceName -ErrorAction Stop;if($s.Status -ne 'Stopped'){Stop-Service -Name $ServiceName -Force;$s.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(15))}}catch{}
  Get-ChildItem -LiteralPath $PayloadDir -Recurse -File | ForEach-Object {
    $r=Rel $PayloadDir $_.FullName;$d=Join-Path $AppDir $r;New-Item -ItemType Directory -Force -Path (Split-Path -Parent $d)|Out-Null
    if(Test-Path -LiteralPath $d -PathType Leaf){$b=Join-Path $backup $r;New-Item -ItemType Directory -Force -Path (Split-Path -Parent $b)|Out-Null;Copy-Item -LiteralPath $d -Destination $b -Force}else{$created.Add($d)}
    Copy-Item -LiteralPath $_.FullName -Destination $d -Force
  }
  try{Start-Service -Name $ServiceName -ErrorAction SilentlyContinue}catch{}
  Start-Process -FilePath (Join-Path $AppDir 'MobileConnector.exe') -WorkingDirectory $AppDir
  exit 0
}catch{
  try{Get-ChildItem -LiteralPath $backup -Recurse -File | ForEach-Object {$r=Rel $backup $_.FullName;$d=Join-Path $AppDir $r;New-Item -ItemType Directory -Force -Path (Split-Path -Parent $d)|Out-Null;Copy-Item -LiteralPath $_.FullName -Destination $d -Force};$created|ForEach-Object{Remove-Item -LiteralPath $_ -Force -ErrorAction SilentlyContinue}}catch{}
  try{Start-Service -Name $ServiceName -ErrorAction SilentlyContinue}catch{}
  try{Start-Process -FilePath (Join-Path $AppDir 'MobileConnector.exe') -WorkingDirectory $AppDir}catch{}
  exit 1
}
";
}
