using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// GitHub-backed updater. 4.8.9 can still consume the full-Setup fields in stable.json.
/// 4.8.10+ additionally understands a component manifest and downloads only components
/// whose content hash differs from the installed state.
/// </summary>
internal sealed class GitHubUpdateController : IDisposable
{
    private const string ManifestUrl =
        "https://raw.githubusercontent.com/AghaJ0n/MobileConnector-Releases/main/stable.json";
    private const string ComponentStateFile = "components.json";
    private const string DriverBrokerServiceName = "MobileConnectorDriverBroker";

    private static readonly HashSet<string> AllowedComponentIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "core", "runtime", "scrcpy", "driverbank"
    };

    private static readonly ConditionalWeakTable<Form, GitHubUpdateController> Instances = new();
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly Form _form;
    private readonly CancellationTokenSource _lifetime = new();
    private LinkLabel? _updateLink;
    private bool _checking;

    private GitHubUpdateController(Form form)
    {
        _form = form;
        CleanupOldUpdateStaging();
        _form.Shown += FormShown;
        _form.FormClosed += (_, _) => Dispose();
    }

    public static void Attach(Form form)
    {
        if (Instances.TryGetValue(form, out _)) return;
        var controller = new GitHubUpdateController(form);
        Instances.Add(form, controller);
    }

    private async void FormShown(object? sender, EventArgs e)
    {
        InstallUpdateLink();
        try
        {
            await Task.Delay(2500, _lifetime.Token);
            await CheckAndPromptAsync(showUpToDate: false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }

    private void InstallUpdateLink()
    {
        if (_updateLink is not null || _form.IsDisposed) return;

        var advanced = EnumerateControls(_form)
            .OfType<LinkLabel>()
            .FirstOrDefault(x => x.Text.Contains("حالت پیشرفته", StringComparison.OrdinalIgnoreCase));

        if (advanced?.Parent is not TableLayoutPanel footer || footer.RowCount < 1)
            return;

        try
        {
            footer.SuspendLayout();
            footer.ColumnCount = 4;
            footer.ColumnStyles.Clear();
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15));

            footer.SetColumn(advanced, 3);

            _updateLink = new LinkLabel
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
            _updateLink.LinkClicked += async (_, _) => await CheckAndPromptAsync(showUpToDate: true);
            footer.Controls.Add(_updateLink, 2, 0);
        }
        finally
        {
            footer.ResumeLayout(true);
        }
    }

    private static IEnumerable<Control> EnumerateControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control nested in EnumerateControls(child))
                yield return nested;
        }
    }

    private async Task CheckAndPromptAsync(bool showUpToDate)
    {
        if (_checking || _form.IsDisposed || !_form.Visible) return;

        _checking = true;
        string originalText = _updateLink?.Text ?? string.Empty;
        if (_updateLink is not null)
        {
            _updateLink.Text = "در حال بررسی…";
            _updateLink.Enabled = false;
        }

        try
        {
            StableManifest stable = await FetchStableManifestAsync(_lifetime.Token);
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

            IncrementalPlan? incremental = await TryCreateIncrementalPlanAsync(stable, _lifetime.Token);
            if (incremental is not null && incremental.ChangedComponents.Count > 0)
            {
                long bytes = incremental.ChangedComponents.Sum(x => Math.Max(0, x.Size));
                string message =
                    $"MobileConnector {stable.Version} آماده است.\n" +
                    $"این بار فقط {incremental.ChangedComponents.Count} بخش تغییرکرده دانلود می‌شود ({FormatBytes(bytes)}).\n" +
                    "هر بسته قبل از نصب با SHA-256 بررسی می‌شود." +
                    (string.IsNullOrWhiteSpace(stable.Notes) ? string.Empty : $"\n\n{stable.Notes}");

                DialogResult answer = AppDialog.Show(
                    _form,
                    "آپدیت افزایشی آماده است",
                    message,
                    AppDialogKind.Information,
                    "دانلود و نصب",
                    "بعداً",
                    DialogResult.OK,
                    DialogResult.Cancel);

                if (answer == DialogResult.OK)
                    await DownloadAndApplyIncrementalAsync(incremental, _lifetime.Token);
                return;
            }

            DialogResult fullAnswer = AppDialog.Show(
                _form,
                "نسخه جدید آماده است",
                $"MobileConnector {stable.Version} آماده دانلود است.\n" +
                "برای این ارتقا یک بار Setup کامل دریافت می‌شود. نسخه‌های بعدی می‌توانند فقط اجزای تغییرکرده را بگیرند.\n" +
                "فایل Setup قبل از اجرا با SHA-256 بررسی خواهد شد." +
                (string.IsNullOrWhiteSpace(stable.Notes) ? string.Empty : $"\n\n{stable.Notes}"),
                AppDialogKind.Information,
                "دانلود و نصب",
                "بعداً",
                DialogResult.OK,
                DialogResult.Cancel);

            if (fullAnswer != DialogResult.OK) return;
            string setupPath = await DownloadVerifiedSetupAsync(stable, _lifetime.Token);
            LaunchInstallerAndExit(setupPath);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (HttpRequestException ex)
        {
            if (showUpToDate)
            {
                AppDialog.Show(
                    _form,
                    "بررسی به‌روزرسانی",
                    "سرور عمومی به‌روزرسانی GitHub در دسترس نیست یا اینترنت قطع است.\n" + Friendly(ex.Message),
                    AppDialogKind.Warning,
                    "باشه");
            }
        }
        catch (Exception ex)
        {
            if (showUpToDate)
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
            if (_updateLink is not null && !_updateLink.IsDisposed)
            {
                _updateLink.Text = string.IsNullOrWhiteSpace(originalText) ? "بررسی آپدیت" : originalText;
                _updateLink.Enabled = true;
            }
        }
    }

    private async Task<StableManifest> FetchStableManifestAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ManifestUrl);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        JsonElement root = doc.RootElement;

        string version = Required(root, "version");
        string downloadUrl = Required(root, "downloadUrl");
        string sha256 = Required(root, "sha256").Trim().ToLowerInvariant();
        string? notes = OptionalString(root, "notes");
        string? incrementalManifestUrl = OptionalString(root, "incrementalManifestUrl");

        _ = ParseVersion(version);
        ValidateGitHubUrl(downloadUrl, "آدرس دانلود Update معتبر نیست.");
        ValidateSha256(sha256, "SHA-256 نسخه جدید معتبر نیست.");
        if (!string.IsNullOrWhiteSpace(incrementalManifestUrl))
            ValidateGitHubUrl(incrementalManifestUrl, "آدرس manifest افزایشی معتبر نیست.");

        return new StableManifest(version, downloadUrl, sha256, notes, incrementalManifestUrl);
    }

    private async Task<IncrementalPlan?> TryCreateIncrementalPlanAsync(
        StableManifest stable,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(stable.IncrementalManifestUrl)) return null;

        Dictionary<string, string>? installed = ReadInstalledComponentState();
        if (installed is null || installed.Count == 0) return null;

        try
        {
            IncrementalManifest manifest = await FetchIncrementalManifestAsync(
                stable.IncrementalManifestUrl,
                cancellationToken);

            if (!ParseVersion(manifest.Version).Equals(ParseVersion(stable.Version)))
                throw new InvalidOperationException("نسخه manifest افزایشی با نسخه Stable یکسان نیست.");

            var changed = manifest.Components
                .Where(component => !installed.TryGetValue(component.Id, out string? hash) ||
                                    !hash.Equals(component.ContentHash, StringComparison.OrdinalIgnoreCase))
                .ToList();

            return new IncrementalPlan(stable.Version, manifest.Components, changed);
        }
        catch
        {
            // A malformed/unavailable incremental manifest must never block a safe full Setup fallback.
            return null;
        }
    }

    private async Task<IncrementalManifest> FetchIncrementalManifestAsync(
        string url,
        CancellationToken cancellationToken)
    {
        ValidateGitHubUrl(url, "آدرس manifest افزایشی معتبر نیست.");
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        JsonElement root = doc.RootElement;

        string version = Required(root, "version");
        _ = ParseVersion(version);
        if (!root.TryGetProperty("components", out JsonElement componentsNode) ||
            componentsNode.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("فهرست components در manifest افزایشی وجود ندارد.");

        var components = new List<UpdateComponent>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement node in componentsNode.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("ساختار component معتبر نیست.");

            string id = Required(node, "id").Trim().ToLowerInvariant();
            string contentHash = Required(node, "contentHash").Trim().ToLowerInvariant();
            string packageUrl = Required(node, "packageUrl");
            string packageSha256 = Required(node, "packageSha256").Trim().ToLowerInvariant();
            long size = node.TryGetProperty("size", out JsonElement sizeNode) && sizeNode.TryGetInt64(out long parsed)
                ? parsed
                : 0;

            if (!AllowedComponentIds.Contains(id) || !seen.Add(id))
                throw new InvalidOperationException("شناسه component معتبر نیست.");
            ValidateSha256(contentHash, "contentHash component معتبر نیست.");
            ValidateSha256(packageSha256, "SHA-256 بسته component معتبر نیست.");
            ValidateGitHubUrl(packageUrl, "آدرس بسته component معتبر نیست.");
            if (size < 0) throw new InvalidOperationException("حجم بسته component معتبر نیست.");

            components.Add(new UpdateComponent(id, contentHash, packageUrl, packageSha256, size));
        }

        if (components.Count == 0 || !AllowedComponentIds.All(id => seen.Contains(id)))
            throw new InvalidOperationException("manifest افزایشی همه اجزای لازم را ندارد.");

        return new IncrementalManifest(version, components);
    }

    private static Dictionary<string, string>? ReadInstalledComponentState()
    {
        string path = Path.Combine(AppContext.BaseDirectory, ComponentStateFile);
        if (!File.Exists(path)) return null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("components", out JsonElement node) ||
                node.ValueKind != JsonValueKind.Object)
                return null;

            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty property in node.EnumerateObject())
            {
                if (!AllowedComponentIds.Contains(property.Name) || property.Value.ValueKind != JsonValueKind.String)
                    continue;
                string? hash = property.Value.GetString();
                if (!string.IsNullOrWhiteSpace(hash) && IsSha256(hash))
                    result[property.Name] = hash.Trim().ToLowerInvariant();
            }
            return result;
        }
        catch
        {
            return null;
        }
    }

    private async Task DownloadAndApplyIncrementalAsync(
        IncrementalPlan plan,
        CancellationToken cancellationToken)
    {
        string updateRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MobileConnector",
            "Updates",
            $"incremental-{plan.Version}-{Guid.NewGuid():N}");
        string downloads = Path.Combine(updateRoot, "downloads");
        string payload = Path.Combine(updateRoot, "payload");
        Directory.CreateDirectory(downloads);
        Directory.CreateDirectory(payload);

        long bytes = plan.ChangedComponents.Sum(x => Math.Max(0, x.Size));
        using var progress = CreateProgressDialog(
            $"در حال دریافت اجزای نسخه {plan.Version}…",
            $"فقط بخش‌های تغییرکرده دانلود می‌شوند ({FormatBytes(bytes)}). سپس SHA-256 بررسی می‌شود.");
        progress.Show(_form);
        progress.Refresh();

        try
        {
            foreach (UpdateComponent component in plan.ChangedComponents)
            {
                string packagePath = Path.Combine(downloads, component.Id + ".zip");
                await DownloadVerifiedFileAsync(
                    component.PackageUrl,
                    component.PackageSha256,
                    packagePath,
                    cancellationToken);
                ExtractPackageSafely(packagePath, payload);
            }

            WriteTargetComponentState(payload, plan);
            LaunchIncrementalApplierAndExit(updateRoot, payload);
        }
        finally
        {
            if (!progress.IsDisposed) progress.Close();
        }
    }

    private static void ExtractPackageSafely(string packagePath, string payloadRoot)
    {
        string expectedRoot = Path.GetFullPath(payloadRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using ZipArchive archive = ZipFile.OpenRead(packagePath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(relative)) continue;
            if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Any(p => p is ".." or "."))
                throw new InvalidDataException("مسیر داخل بسته Update امن نیست.");

            string destination = Path.GetFullPath(Path.Combine(payloadRoot, relative));
            if (!destination.StartsWith(expectedRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("مسیر داخل بسته Update خارج از محدوده مجاز است.");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            if (File.Exists(destination))
                throw new InvalidDataException("دو component یک فایل مشترک دارند: " + entry.FullName);

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, overwrite: false);
        }
    }

    private static void WriteTargetComponentState(string payloadRoot, IncrementalPlan plan)
    {
        var components = plan.AllComponents.ToDictionary(
            x => x.Id,
            x => x.ContentHash,
            StringComparer.OrdinalIgnoreCase);
        var state = new
        {
            schema = 1,
            version = plan.Version,
            components
        };
        string json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(payloadRoot, ComponentStateFile), json, new UTF8Encoding(false));
    }

    private void LaunchIncrementalApplierAndExit(string updateRoot, string payloadRoot)
    {
        string scriptPath = Path.Combine(updateRoot, "apply-update.ps1");
        File.WriteAllText(scriptPath, IncrementalApplyScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = updateRoot,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-File");
        start.ArgumentList.Add(scriptPath);
        start.ArgumentList.Add("-AppDir");
        start.ArgumentList.Add(Path.GetFullPath(AppContext.BaseDirectory));
        start.ArgumentList.Add("-PayloadDir");
        start.ArgumentList.Add(Path.GetFullPath(payloadRoot));
        start.ArgumentList.Add("-SourcePid");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        start.ArgumentList.Add("-ServiceName");
        start.ArgumentList.Add(DriverBrokerServiceName);

        Process.Start(start) ?? throw new InvalidOperationException("اجرای Update Host ممکن نشد.");
        _form.BeginInvoke(new Action(Application.Exit));
    }

    private async Task<string> DownloadVerifiedSetupAsync(
        StableManifest manifest,
        CancellationToken cancellationToken)
    {
        string updateRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MobileConnector",
            "Updates");
        Directory.CreateDirectory(updateRoot);

        string finalPath = Path.Combine(updateRoot, $"MobileConnector-Setup-v{manifest.Version}.exe");
        string tempPath = finalPath + ".download";
        TryDelete(tempPath);

        using var progress = CreateProgressDialog(
            $"در حال دانلود MobileConnector {manifest.Version}…",
            "این ارتقا یک بار Setup کامل است. بعد از آن Updateهای عادی می‌توانند افزایشی باشند.");
        progress.Show(_form);
        progress.Refresh();

        try
        {
            await DownloadVerifiedFileAsync(
                manifest.DownloadUrl,
                manifest.Sha256,
                tempPath,
                cancellationToken);
            File.Move(tempPath, finalPath, true);
            return finalPath;
        }
        finally
        {
            if (!progress.IsDisposed) progress.Close();
            TryDelete(tempPath);
        }
    }

    private static async Task DownloadVerifiedFileAsync(
        string url,
        string expectedSha256,
        string destination,
        CancellationToken cancellationToken)
    {
        ValidateGitHubUrl(url, "آدرس دانلود معتبر نیست.");
        ValidateSha256(expectedSha256, "SHA-256 دانلود معتبر نیست.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        TryDelete(destination);

        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
        await using (var target = new FileStream(
            destination,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            1024 * 128,
            useAsync: true))
        {
            await source.CopyToAsync(target, cancellationToken);
        }

        string actual = await Sha256Async(destination, cancellationToken);
        if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(destination);
            throw new InvalidOperationException("SHA-256 فایل دانلودشده با نسخه منتشرشده در GitHub مطابقت ندارد؛ نصب متوقف شد.");
        }
    }

    private Form CreateProgressDialog(string title, string detail)
    {
        var dialog = new Form
        {
            Text = "MobileConnector | به‌روزرسانی",
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(560, 176),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ControlBox = false,
            ShowInTaskbar = false,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 10f),
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = false
        };
        try { dialog.Icon = _form.Icon; } catch { }

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 1,
            Padding = new Padding(28, 22, 28, 22),
            Margin = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = title,
            ForeColor = Color.FromArgb(20, 32, 49),
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = detail,
            ForeColor = Color.FromArgb(103, 116, 135),
            TextAlign = ContentAlignment.MiddleRight
        }, 0, 1);
        layout.Controls.Add(new ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 20,
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 25
        }, 0, 2);
        dialog.Controls.Add(layout);
        return dialog;
    }

    private void LaunchInstallerAndExit(string setupPath)
    {
        var start = new ProcessStartInfo
        {
            FileName = setupPath,
            Arguments = "/SILENT /CLOSEAPPLICATIONS",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(setupPath) ?? Environment.CurrentDirectory
        };

        Process.Start(start);
        _form.BeginInvoke(new Action(Application.Exit));
    }

    private static Version ParseVersion(string value)
    {
        string clean = value.Split(new[] { '+', '-' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        if (!Version.TryParse(clean, out Version? version))
            throw new InvalidOperationException($"نسخه نامعتبر است: {value}");
        return version;
    }

    private static string Required(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out JsonElement node) || node.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException($"فیلد {property} در manifest Update وجود ندارد.");
        string? value = node.GetString();
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"فیلد {property} در manifest Update خالی است.");
        return value;
    }

    private static string? OptionalString(JsonElement root, string property) =>
        root.TryGetProperty(property, out JsonElement node) && node.ValueKind == JsonValueKind.String
            ? node.GetString()
            : null;

    private static void ValidateGitHubUrl(string value, string error)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ||
            !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !IsAllowedGitHubHost(uri.Host))
            throw new InvalidOperationException(error);
    }

    private static bool IsAllowedGitHubHost(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsSha256(string value) =>
        value.Trim().Length == 64 && value.Trim().All(Uri.IsHexDigit);

    private static void ValidateSha256(string value, string error)
    {
        if (!IsSha256(value)) throw new InvalidOperationException(error);
    }

    private static async Task<string> Sha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 128,
            useAsync: true);
        using var sha = SHA256.Create();
        byte[] hash = await sha.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileConnector-Updater/2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "حجم کم";
        double value = bytes;
        string[] units = { "B", "KB", "MB", "GB" };
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.#} {units[unit]}";
    }

    private static string Friendly(string? message) =>
        string.IsNullOrWhiteSpace(message)
            ? "جزئیات بیشتری دریافت نشد."
            : message.Replace("\r", " ").Replace("\n", " ").Trim();

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void CleanupOldUpdateStaging()
    {
        try
        {
            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MobileConnector",
                "Updates");
            if (!Directory.Exists(root)) return;
            foreach (string dir in Directory.EnumerateDirectories(root, "incremental-*"))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-7))
                        Directory.Delete(dir, recursive: true);
                }
                catch { }
            }
        }
        catch { }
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
        IReadOnlyList<UpdateComponent> AllComponents,
        IReadOnlyList<UpdateComponent> ChangedComponents);

    private const string IncrementalApplyScript = @"
param(
    [Parameter(Mandatory=$true)][string]$AppDir,
    [Parameter(Mandatory=$true)][string]$PayloadDir,
    [Parameter(Mandatory=$true)][int]$SourcePid,
    [Parameter(Mandatory=$true)][string]$ServiceName
)
$ErrorActionPreference = 'Stop'
$stageRoot = Split-Path -Parent $PayloadDir
$backupRoot = Join-Path $stageRoot 'backup'
$createdList = Join-Path $stageRoot 'created.txt'
New-Item -ItemType Directory -Force -Path $backupRoot | Out-Null

function Relative([string]$base, [string]$full) {
    $baseFull = [IO.Path]::GetFullPath($base).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $fullPath = [IO.Path]::GetFullPath($full)
    if (-not $fullPath.StartsWith($baseFull, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe update path.' }
    return $fullPath.Substring($baseFull.Length)
}

try {
    try { Wait-Process -Id $SourcePid -ErrorAction SilentlyContinue } catch { }

    try {
        $svc = Get-Service -Name $ServiceName -ErrorAction Stop
        if ($svc.Status -ne 'Stopped') {
            Stop-Service -Name $ServiceName -Force -ErrorAction Stop
            $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(15))
        }
    } catch { }

    $created = New-Object System.Collections.Generic.List[string]
    $files = Get-ChildItem -LiteralPath $PayloadDir -Recurse -File
    foreach ($file in $files) {
        $rel = Relative $PayloadDir $file.FullName
        $dest = Join-Path $AppDir $rel
        $destDir = Split-Path -Parent $dest
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null

        if (Test-Path -LiteralPath $dest -PathType Leaf) {
            $backup = Join-Path $backupRoot $rel
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $backup) | Out-Null
            Copy-Item -LiteralPath $dest -Destination $backup -Force
        } else {
            $created.Add($dest)
        }

        Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
    }

    $created | Set-Content -LiteralPath $createdList -Encoding UTF8
    try { Start-Service -Name $ServiceName -ErrorAction SilentlyContinue } catch { }
    Start-Process -FilePath (Join-Path $AppDir 'MobileConnector.exe') -WorkingDirectory $AppDir
    exit 0
}
catch {
    try {
        if (Test-Path -LiteralPath $backupRoot) {
            Get-ChildItem -LiteralPath $backupRoot -Recurse -File | ForEach-Object {
                $rel = Relative $backupRoot $_.FullName
                $dest = Join-Path $AppDir $rel
                New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
                Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
            }
        }
        if (Test-Path -LiteralPath $createdList) {
            Get-Content -LiteralPath $createdList | ForEach-Object {
                if (-not [string]::IsNullOrWhiteSpace($_)) { Remove-Item -LiteralPath $_ -Force -ErrorAction SilentlyContinue }
            }
        }
    } catch { }
    try { Start-Service -Name $ServiceName -ErrorAction SilentlyContinue } catch { }
    try { Start-Process -FilePath (Join-Path $AppDir 'MobileConnector.exe') -WorkingDirectory $AppDir } catch { }
    exit 1
}
";
}
