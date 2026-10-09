using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// 4.8.11 updater UX: keeps the user informed from download start through verification,
/// hand-off, installation, restart, and final success/failure notification.
/// </summary>
internal sealed class GitHubUpdateControllerV4811 : IDisposable
{
    private const string StableUrl = "https://raw.githubusercontent.com/AghaJ0n/MobileConnector-Releases/main/stable.json";
    private const string StateFileName = "components.json";
    private const string BrokerService = "MobileConnectorDriverBroker";

    private static readonly HashSet<string> AllowedIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "core", "runtime", "scrcpy", "driverbank"
    };

    private static readonly ConditionalWeakTable<Form, GitHubUpdateControllerV4811> Instances = new();
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly Form _form;
    private readonly CancellationTokenSource _lifetime = new();
    private LinkLabel? _link;
    private bool _checking;

    private GitHubUpdateControllerV4811(Form form)
    {
        _form = form;
        _form.Shown += OnShown;
        _form.FormClosed += (_, _) => Dispose();
    }

    public static void Attach(Form form)
    {
        if (Instances.TryGetValue(form, out _)) return;
        Instances.Add(form, new GitHubUpdateControllerV4811(form));
    }

    private async void OnShown(object? sender, EventArgs e)
    {
        InstallLink();
        ShowPostUpdateNotice();

        try
        {
            await Task.Delay(2500, _lifetime.Token);
            await CheckAsync(showUpToDate: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }

    private void ShowPostUpdateNotice()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--update-complete", StringComparison.OrdinalIgnoreCase))
            {
                string version = i + 1 < args.Length ? args[i + 1] : Application.ProductVersion;
                AppDialog.Show(
                    _form,
                    "به‌روزرسانی انجام شد",
                    $"MobileConnector با موفقیت به نسخه {version} به‌روزرسانی شد.",
                    AppDialogKind.Information,
                    "باشه");
                return;
            }

            if (args[i].Equals("--update-failed", StringComparison.OrdinalIgnoreCase))
            {
                string version = i + 1 < args.Length ? args[i + 1] : "جدید";
                AppDialog.Show(
                    _form,
                    "به‌روزرسانی کامل نشد",
                    $"نصب نسخه {version} کامل نشد و نسخه قبلی دوباره اجرا شد. فایل‌های قبلی تا حد ممکن بازگردانی شده‌اند.",
                    AppDialogKind.Warning,
                    "باشه");
                return;
            }
        }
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
        finally
        {
            footer.ResumeLayout(true);
        }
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
        if (_link is not null)
        {
            _link.Text = "در حال بررسی…";
            _link.Enabled = false;
        }

        try
        {
            StableManifest stable = await FetchStableAsync(_lifetime.Token);
            Version current = ParseVersion(Application.ProductVersion);
            Version latest = ParseVersion(stable.Version);

            if (latest <= current)
            {
                if (showUpToDate)
                {
                    AppDialog.Show(
                        _form,
                        "به‌روزرسانی",
                        $"نسخه {current} روی سیستم نصب است و فعلاً نسخه جدیدتری منتشر نشده.",
                        AppDialogKind.Information,
                        "باشه");
                }
                return;
            }

            IncrementalPlan? plan = await TryBuildPlanAsync(stable, _lifetime.Token);
            if (plan is not null && plan.Changed.Count > 0)
            {
                long bytes = plan.Changed.Sum(x => Math.Max(0, x.Size));
                DialogResult answer = AppDialog.Show(
                    _form,
                    "آپدیت افزایشی آماده است",
                    $"MobileConnector {stable.Version} آماده است.\nفقط {plan.Changed.Count} بخش تغییرکرده دانلود می‌شود ({FormatBytes(bytes)}).\nدر تمام مراحل، وضعیت دانلود، بررسی و نصب روی صفحه نمایش داده می‌شود." + Notes(stable.Notes),
                    AppDialogKind.Information,
                    "دانلود و نصب",
                    "بعداً",
                    DialogResult.OK,
                    DialogResult.Cancel);

                if (answer == DialogResult.OK)
                    await ApplyIncrementalAsync(plan, _lifetime.Token);
                return;
            }

            DialogResult full = AppDialog.Show(
                _form,
                "نسخه جدید آماده است",
                $"MobileConnector {stable.Version} آماده است.\nبرای این ارتقا یک بار Setup کامل دانلود می‌شود. درصد دانلود، بررسی فایل و مرحله نصب به‌صورت واضح نمایش داده خواهد شد." + Notes(stable.Notes),
                AppDialogKind.Information,
                "دانلود و نصب",
                "بعداً",
                DialogResult.OK,
                DialogResult.Cancel);

            if (full == DialogResult.OK)
                await ApplyFullSetupAsync(stable, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_form.IsDisposed)
            {
                AppDialog.Show(
                    _form,
                    "به‌روزرسانی انجام نشد",
                    Friendly(ex.Message),
                    AppDialogKind.Error,
                    "باشه");
            }
        }
        finally
        {
            _checking = false;
            if (_link is not null && !_link.IsDisposed)
            {
                _link.Text = "بررسی آپدیت";
                _link.Enabled = true;
            }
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
                .Where(c => !installed.TryGetValue(c.Id, out string? value) ||
                            !value.Equals(c.ContentHash, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return new IncrementalPlan(stable.Version, manifest.Components, changed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch
        {
            return null;
        }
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

            if (!AllowedIds.Contains(id) || !seen.Add(id))
                throw new InvalidDataException("شناسه component معتبر نیست.");
            ValidateHash(contentHash);
            ValidateHash(packageHash);
            ValidateUrl(packageUrl);
            components.Add(new UpdateComponent(id, contentHash, packageUrl, packageHash, Math.Max(0, size)));
        }

        if (!AllowedIds.All(seen.Contains))
            throw new InvalidDataException("manifest افزایشی همه اجزای لازم را ندارد.");
        return new IncrementalManifest(version, components);
    }

    private static Dictionary<string, string>? ReadInstalledState()
    {
        string path = Path.Combine(AppContext.BaseDirectory, StateFileName);
        if (!File.Exists(path)) return null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("components", out JsonElement node) || node.ValueKind != JsonValueKind.Object)
                return null;

            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in node.EnumerateObject())
            {
                if (!AllowedIds.Contains(property.Name) || property.Value.ValueKind != JsonValueKind.String) continue;
                string? hash = property.Value.GetString();
                if (!string.IsNullOrWhiteSpace(hash) && IsHash(hash))
                    result[property.Name] = hash.ToLowerInvariant();
            }
            return result.Count > 0 ? result : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task ApplyIncrementalAsync(IncrementalPlan plan, CancellationToken parentToken)
    {
        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MobileConnector",
            "Updates",
            $"incremental-{plan.Version}-{Guid.NewGuid():N}");
        string payload = Path.Combine(root, "payload");
        string downloads = Path.Combine(root, "downloads");
        Directory.CreateDirectory(payload);
        Directory.CreateDirectory(downloads);

        bool cancelledByUser = false;
        using var localCancel = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        using var progress = new UpdateProgressWindow(_form.Icon, plan.Version);
        progress.CancelRequested += () =>
        {
            cancelledByUser = true;
            localCancel.Cancel();
        };

        progress.Show(_form);
        progress.SetPhase("آماده‌سازی به‌روزرسانی…", "در حال آماده کردن فهرست بخش‌های تغییرکرده.", true);
        await Task.Delay(250, localCancel.Token);

        long totalBytes = plan.Changed.Sum(x => Math.Max(0, x.Size));
        long completedBytes = 0;

        try
        {
            foreach (UpdateComponent component in plan.Changed)
            {
                string displayName = ComponentName(component.Id);
                string zip = Path.Combine(downloads, component.Id + ".zip");
                long baseBytes = completedBytes;

                progress.SetPhase(
                    "در حال دانلود به‌روزرسانی…",
                    $"در حال دریافت {displayName}",
                    false);

                await DownloadVerifiedAsync(
                    component.PackageUrl,
                    component.PackageSha256,
                    zip,
                    localCancel.Token,
                    (received, _) => progress.ReportDownload(
                        baseBytes + received,
                        totalBytes > 0 ? totalBytes : null,
                        $"در حال دریافت {displayName}"),
                    () => progress.SetPhase(
                        "در حال بررسی صحت فایل‌ها…",
                        $"در حال بررسی SHA-256 بخش {displayName}",
                        true));

                completedBytes += component.Size > 0 ? component.Size : new FileInfo(zip).Length;
                progress.SetPhase(
                    "در حال آماده‌سازی فایل‌ها…",
                    $"در حال باز کردن بسته {displayName}",
                    true);
                ExtractSafe(zip, payload);
            }

            progress.SetPhase(
                "در حال آماده‌سازی نصب…",
                "دانلود کامل شد. برنامه برای جایگزینی فایل‌ها چند لحظه بسته می‌شود.",
                true);
            progress.DisableCancel();
            WriteState(payload, plan);
            await Task.Delay(450, parentToken);
            progress.AllowClose();
            LaunchApplier(root, payload, plan.Version);
        }
        catch (OperationCanceledException) when (cancelledByUser && !parentToken.IsCancellationRequested)
        {
            progress.AllowClose();
            progress.Close();
            TryDeleteDirectory(root);
            AppDialog.Show(
                _form,
                "به‌روزرسانی لغو شد",
                "دانلود متوقف شد و هیچ تغییری در نسخه نصب‌شده ایجاد نشد.",
                AppDialogKind.Information,
                "باشه");
        }
        finally
        {
            if (!progress.IsDisposed)
            {
                progress.AllowClose();
                progress.Close();
            }
        }
    }

    private async Task ApplyFullSetupAsync(StableManifest stable, CancellationToken parentToken)
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MobileConnector",
            "Updates");
        Directory.CreateDirectory(folder);
        string final = Path.Combine(folder, $"MobileConnector-Setup-v{stable.Version}.exe");
        string temp = final + ".download";

        bool cancelledByUser = false;
        using var localCancel = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        using var progress = new UpdateProgressWindow(_form.Icon, stable.Version);
        progress.CancelRequested += () =>
        {
            cancelledByUser = true;
            localCancel.Cancel();
        };

        progress.Show(_form);
        progress.SetPhase("آماده‌سازی به‌روزرسانی…", "در حال آماده شدن برای دریافت Setup جدید.", true);
        await Task.Delay(250, localCancel.Token);

        try
        {
            progress.SetPhase("در حال دانلود به‌روزرسانی…", "در حال دریافت Setup کامل", false);
            await DownloadVerifiedAsync(
                stable.DownloadUrl,
                stable.Sha256,
                temp,
                localCancel.Token,
                (received, total) => progress.ReportDownload(received, total, "در حال دریافت Setup کامل"),
                () => progress.SetPhase(
                    "در حال بررسی صحت فایل‌ها…",
                    "دانلود تمام شد؛ SHA-256 فایل Setup در حال بررسی است.",
                    true));

            File.Move(temp, final, true);
            progress.SetPhase(
                "در حال شروع نصب…",
                "فایل تأیید شد. پنجره نصب MobileConnector تا پایان عملیات نمایش داده می‌شود.",
                true);
            progress.DisableCancel();
            await Task.Delay(500, parentToken);
            progress.AllowClose();
            LaunchSetup(final);
        }
        catch (OperationCanceledException) when (cancelledByUser && !parentToken.IsCancellationRequested)
        {
            TryDelete(temp);
            progress.AllowClose();
            progress.Close();
            AppDialog.Show(
                _form,
                "به‌روزرسانی لغو شد",
                "دانلود متوقف شد و نسخه فعلی بدون تغییر باقی ماند.",
                AppDialogKind.Information,
                "باشه");
        }
        finally
        {
            TryDelete(temp);
            if (!progress.IsDisposed)
            {
                progress.AllowClose();
                progress.Close();
            }
        }
    }

    private static async Task DownloadVerifiedAsync(
        string url,
        string expectedHash,
        string path,
        CancellationToken token,
        Action<long, long?> onProgress,
        Action onVerifying)
    {
        ValidateUrl(url);
        ValidateHash(expectedHash);
        TryDelete(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;

        await using Stream source = await response.Content.ReadAsStreamAsync(token);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
        byte[] buffer = new byte[131072];
        long received = 0;

        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), token);
            if (read == 0) break;
            await target.WriteAsync(buffer.AsMemory(0, read), token);
            received += read;
            onProgress(received, total);
        }

        await target.FlushAsync(token);
        onVerifying();
        string actual = await ShaAsync(path, token);
        if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(path);
            throw new InvalidDataException("SHA-256 فایل دانلودشده معتبر نیست؛ نصب متوقف شد.");
        }
    }

    private static void ExtractSafe(string zipPath, string payload)
    {
        string allowed = Path.GetFullPath(payload).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(relative)) continue;
            if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Any(x => x is ".." or "."))
                throw new InvalidDataException("مسیر داخل بسته Update امن نیست.");

            string destination = Path.GetFullPath(Path.Combine(payload, relative));
            if (!destination.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("مسیر Update نامعتبر است.");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            if (File.Exists(destination))
                throw new InvalidDataException("دو component یک فایل مشترک دارند.");

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, false);
        }
    }

    private static void WriteState(string payload, IncrementalPlan plan)
    {
        Dictionary<string, string> components = plan.All.ToDictionary(
            x => x.Id,
            x => x.ContentHash,
            StringComparer.OrdinalIgnoreCase);
        string json = JsonSerializer.Serialize(
            new { schema = 1, version = plan.Version, components },
            new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(payload, StateFileName), json, new UTF8Encoding(false));
    }

    private void LaunchApplier(string root, string payload, string targetVersion)
    {
        string script = Path.Combine(root, "apply-update.ps1");
        File.WriteAllText(script, ApplyScript, new UTF8Encoding(true));

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = root,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        foreach (string arg in new[]
        {
            "-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-File", script,
            "-AppDir", Path.GetFullPath(AppContext.BaseDirectory),
            "-PayloadDir", Path.GetFullPath(payload),
            "-SourcePid", Environment.ProcessId.ToString(),
            "-ServiceName", BrokerService,
            "-TargetVersion", targetVersion
        })
        {
            psi.ArgumentList.Add(arg);
        }

        if (Process.Start(psi) is null)
            throw new InvalidOperationException("اجرای Update Host ممکن نشد.");
        _form.BeginInvoke(new Action(Application.Exit));
    }

    private void LaunchSetup(string setup)
    {
        var psi = new ProcessStartInfo
        {
            FileName = setup,
            Arguments = "/SILENT /CLOSEAPPLICATIONS /MOBILECONNECTORUPDATE",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(setup)!
        };

        if (Process.Start(psi) is null)
            throw new InvalidOperationException("اجرای Setup ممکن نشد.");
        _form.BeginInvoke(new Action(Application.Exit));
    }

    private static string Required(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement node) ||
            node.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(node.GetString()))
            throw new InvalidDataException($"فیلد {name} در manifest معتبر نیست.");
        return node.GetString()!;
    }

    private static string? Optional(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement node) && node.ValueKind == JsonValueKind.String
            ? node.GetString()
            : null;

    private static Version ParseVersion(string value) =>
        Version.TryParse(value.Split(new[] { '+', '-' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim(), out Version? v)
            ? v
            : throw new InvalidDataException("نسخه Update معتبر نیست.");

    private static bool IsHash(string value) =>
        value.Trim().Length == 64 && value.Trim().All(Uri.IsHexDigit);

    private static void ValidateHash(string value)
    {
        if (!IsHash(value)) throw new InvalidDataException("SHA-256 معتبر نیست.");
    }

    private static void ValidateUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !(uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
              uri.Host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
              uri.Host.Equals("githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
              uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("آدرس Update معتبر نیست.");
    }

    private static string Notes(string? notes) =>
        string.IsNullOrWhiteSpace(notes) ? string.Empty : "\n\n" + notes;

    private static string Friendly(string? message) =>
        string.IsNullOrWhiteSpace(message)
            ? "جزئیات بیشتری دریافت نشد."
            : message.Replace("\r", " ").Replace("\n", " ").Trim();

    private static string FormatBytes(long bytes)
    {
        double n = Math.Max(0, bytes);
        string[] units = { "B", "KB", "MB", "GB" };
        int i = 0;
        while (n >= 1024 && i < units.Length - 1)
        {
            n /= 1024;
            i++;
        }
        return $"{n:0.#} {units[i]}";
    }

    private static string ComponentName(string id) => id.ToLowerInvariant() switch
    {
        "core" => "هسته برنامه",
        "runtime" => "Runtime دات‌نت",
        "scrcpy" => "scrcpy و ADB",
        "driverbank" => "بانک درایورها",
        _ => id
    };

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }

    private static async Task<string> ShaAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
        using var sha = SHA256.Create();
        return Convert.ToHexString(await sha.ComputeHashAsync(stream, token)).ToLowerInvariant();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileConnector-Updater/3.0");
        return client;
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private sealed record StableManifest(
        string Version,
        string DownloadUrl,
        string Sha256,
        string? Notes,
        string? IncrementalManifestUrl);

    private sealed record IncrementalManifest(
        string Version,
        IReadOnlyList<UpdateComponent> Components);

    private sealed record UpdateComponent(
        string Id,
        string ContentHash,
        string PackageUrl,
        string PackageSha256,
        long Size);

    private sealed record IncrementalPlan(
        string Version,
        IReadOnlyList<UpdateComponent> All,
        IReadOnlyList<UpdateComponent> Changed);

    private sealed class UpdateProgressWindow : Form
    {
        private readonly Label _title;
        private readonly Label _detail;
        private readonly Label _numbers;
        private readonly ProgressBar _bar;
        private readonly Button _cancel;
        private bool _allowClose;
        private bool _canCancel = true;

        public event Action? CancelRequested;

        public UpdateProgressWindow(Icon? icon, string version)
        {
            Text = $"MobileConnector {version} | به‌روزرسانی";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(610, 238);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            ShowInTaskbar = true;
            BackColor = Color.White;
            Font = new Font("Segoe UI", 10f);
            RightToLeft = RightToLeft.Yes;
            if (icon is not null) Icon = icon;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                RowCount = 5,
                ColumnCount = 1,
                Padding = new Padding(28, 22, 28, 18)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            _title = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(20, 32, 49),
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleRight
            };
            _detail = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(89, 102, 121),
                TextAlign = ContentAlignment.MiddleRight
            };
            _bar = new ProgressBar
            {
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 24
            };
            _numbers = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(70, 84, 104),
                Text = "در حال شروع…",
                TextAlign = ContentAlignment.MiddleRight
            };
            _cancel = new Button
            {
                Anchor = AnchorStyles.Left,
                AutoSize = true,
                MinimumSize = new Size(112, 34),
                Text = "لغو دانلود",
                Cursor = Cursors.Hand
            };
            _cancel.Click += (_, _) => RequestCancel();

            var buttonHost = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            buttonHost.Controls.Add(_cancel);

            layout.Controls.Add(_title, 0, 0);
            layout.Controls.Add(_detail, 0, 1);
            layout.Controls.Add(_bar, 0, 2);
            layout.Controls.Add(_numbers, 0, 3);
            layout.Controls.Add(buttonHost, 0, 4);
            Controls.Add(layout);
        }

        public void SetPhase(string title, string detail, bool indeterminate)
        {
            if (IsDisposed) return;
            _title.Text = title;
            _detail.Text = detail;
            if (indeterminate)
            {
                _bar.Style = ProgressBarStyle.Marquee;
                _bar.MarqueeAnimationSpeed = 24;
                _numbers.Text = "در حال انجام…";
            }
            else
            {
                _bar.Style = ProgressBarStyle.Continuous;
                _bar.MarqueeAnimationSpeed = 0;
            }
            Refresh();
        }

        public void ReportDownload(long received, long? total, string detail)
        {
            if (IsDisposed) return;
            _detail.Text = detail;
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.MarqueeAnimationSpeed = 0;

            if (total is > 0)
            {
                int percent = (int)Math.Clamp(received * 100L / total.Value, 0, 100);
                _bar.Value = percent;
                _numbers.Text = $"{percent}% — {FormatBytes(received)} از {FormatBytes(total.Value)}";
            }
            else
            {
                _bar.Value = 0;
                _numbers.Text = $"دریافت‌شده: {FormatBytes(received)}";
            }
        }

        public void DisableCancel()
        {
            _canCancel = false;
            _cancel.Enabled = false;
            _cancel.Text = "در حال نصب…";
        }

        public void AllowClose() => _allowClose = true;

        private void RequestCancel()
        {
            if (!_canCancel) return;
            _canCancel = false;
            _cancel.Enabled = false;
            _cancel.Text = "در حال لغو…";
            _detail.Text = "در حال متوقف کردن دانلود؛ لطفاً چند لحظه صبر کنید.";
            CancelRequested?.Invoke();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }
    }

    private const string ApplyScript = @"
param(
  [string]$AppDir,
  [string]$PayloadDir,
  [int]$SourcePid,
  [string]$ServiceName,
  [string]$TargetVersion
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$form=New-Object System.Windows.Forms.Form
$form.Text='MobileConnector | به‌روزرسانی'
$form.StartPosition='CenterScreen'
$form.ClientSize=New-Object System.Drawing.Size(610,220)
$form.FormBorderStyle='FixedDialog'
$form.MaximizeBox=$false
$form.MinimizeBox=$false
$form.ControlBox=$false
$form.TopMost=$true
$form.BackColor=[System.Drawing.Color]::White
$form.RightToLeft='Yes'

$title=New-Object System.Windows.Forms.Label
$title.Location=New-Object System.Drawing.Point(28,20)
$title.Size=New-Object System.Drawing.Size(554,38)
$title.Font=New-Object System.Drawing.Font('Segoe UI',12,[System.Drawing.FontStyle]::Bold)
$title.TextAlign='MiddleRight'

$detail=New-Object System.Windows.Forms.Label
$detail.Location=New-Object System.Drawing.Point(28,61)
$detail.Size=New-Object System.Drawing.Size(554,48)
$detail.Font=New-Object System.Drawing.Font('Segoe UI',9.5)
$detail.TextAlign='MiddleRight'

$bar=New-Object System.Windows.Forms.ProgressBar
$bar.Location=New-Object System.Drawing.Point(28,121)
$bar.Size=New-Object System.Drawing.Size(554,23)
$bar.Minimum=0
$bar.Maximum=100
$bar.Style='Continuous'

$status=New-Object System.Windows.Forms.Label
$status.Location=New-Object System.Drawing.Point(28,153)
$status.Size=New-Object System.Drawing.Size(554,34)
$status.Font=New-Object System.Drawing.Font('Segoe UI',9)
$status.TextAlign='MiddleRight'

$form.Controls.AddRange(@($title,$detail,$bar,$status))
$form.Show()

function Pump(){[System.Windows.Forms.Application]::DoEvents()}
function Stage([string]$t,[string]$d,[int]$v){$title.Text=$t;$detail.Text=$d;$bar.Style='Continuous';$bar.Value=[Math]::Max(0,[Math]::Min(100,$v));$status.Text="$v%";Pump}
function Rel([string]$base,[string]$full){$b=[IO.Path]::GetFullPath($base).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar;$f=[IO.Path]::GetFullPath($full);if(-not $f.StartsWith($b,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe path'};return $f.Substring($b.Length)}
function Wait-Source(){while(Get-Process -Id $SourcePid -ErrorAction SilentlyContinue){Pump;Start-Sleep -Milliseconds 120}}
function Start-App([string]$flag){Start-Process -FilePath (Join-Path $AppDir 'MobileConnector.exe') -ArgumentList @($flag,$TargetVersion) -WorkingDirectory $AppDir}

$root=Split-Path -Parent $PayloadDir
$backup=Join-Path $root 'backup'
New-Item -ItemType Directory -Force -Path $backup | Out-Null
$created=New-Object System.Collections.Generic.List[string]

try{
  Stage 'در حال نصب به‌روزرسانی…' 'در حال بستن نسخه فعلی MobileConnector.' 8
  Wait-Source

  Stage 'در حال نصب به‌روزرسانی…' 'در حال آماده‌سازی سرویس درایور.' 20
  try{$s=Get-Service -Name $ServiceName -ErrorAction Stop;if($s.Status -ne 'Stopped'){Stop-Service -Name $ServiceName -Force;$s.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(15))}}catch{}

  $files=@(Get-ChildItem -LiteralPath $PayloadDir -Recurse -File)
  $count=[Math]::Max(1,$files.Count)
  $index=0
  foreach($file in $files){
    $index++
    $v=30+[int](50*$index/$count)
    Stage 'در حال نصب به‌روزرسانی…' ("در حال جایگزینی فایل‌ها — {0} از {1}" -f $index,$files.Count) $v
    $r=Rel $PayloadDir $file.FullName
    $d=Join-Path $AppDir $r
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $d)|Out-Null
    if(Test-Path -LiteralPath $d -PathType Leaf){
      $b=Join-Path $backup $r
      New-Item -ItemType Directory -Force -Path (Split-Path -Parent $b)|Out-Null
      Copy-Item -LiteralPath $d -Destination $b -Force
    }else{$created.Add($d)}
    Copy-Item -LiteralPath $file.FullName -Destination $d -Force
    Pump
  }

  Stage 'در حال بررسی نهایی…' 'در حال بررسی فایل‌های اصلی و راه‌اندازی مجدد سرویس.' 90
  if(-not (Test-Path -LiteralPath (Join-Path $AppDir 'MobileConnector.exe') -PathType Leaf)){throw 'MobileConnector.exe missing after update'}
  if(-not (Test-Path -LiteralPath (Join-Path $AppDir 'components.json') -PathType Leaf)){throw 'components.json missing after update'}
  try{Start-Service -Name $ServiceName -ErrorAction SilentlyContinue}catch{}

  Stage 'به‌روزرسانی انجام شد' ("نسخه {0} نصب شد. MobileConnector دوباره اجرا می‌شود." -f $TargetVersion) 100
  for($i=0;$i -lt 8;$i++){Pump;Start-Sleep -Milliseconds 100}
  $form.Close()
  Start-App '--update-complete'
  exit 0
}catch{
  try{
    $title.Text='به‌روزرسانی کامل نشد'
    $detail.Text='در حال بازگردانی نسخه قبلی؛ برنامه را نبندید.'
    $bar.Style='Marquee'
    $status.Text='در حال بازیابی…'
    Pump
    Get-ChildItem -LiteralPath $backup -Recurse -File | ForEach-Object {
      $r=Rel $backup $_.FullName
      $d=Join-Path $AppDir $r
      New-Item -ItemType Directory -Force -Path (Split-Path -Parent $d)|Out-Null
      Copy-Item -LiteralPath $_.FullName -Destination $d -Force
      Pump
    }
    $created|ForEach-Object{Remove-Item -LiteralPath $_ -Force -ErrorAction SilentlyContinue}
  }catch{}
  try{Start-Service -Name $ServiceName -ErrorAction SilentlyContinue}catch{}
  $title.Text='به‌روزرسانی انجام نشد'
  $detail.Text='نسخه قبلی بازگردانی شد و دوباره اجرا می‌شود.'
  $bar.Style='Continuous'
  $bar.Value=100
  $status.Text='بازگشت به نسخه قبلی'
  for($i=0;$i -lt 10;$i++){Pump;Start-Sleep -Milliseconds 100}
  $form.Close()
  try{Start-App '--update-failed'}catch{[System.Windows.Forms.MessageBox]::Show('به‌روزرسانی انجام نشد. لطفاً MobileConnector را دوباره اجرا کنید.','MobileConnector')|Out-Null}
  exit 1
}
";
}
