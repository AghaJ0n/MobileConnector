using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;

namespace MRR.MobileConnector;

/// <summary>
/// GitHub-backed updater. Source code may remain private; update metadata and Setup
/// are expected in the public AghaJ0n/MobileConnector-Releases repository.
/// </summary>
internal sealed class GitHubUpdateController : IDisposable
{
    private const string ManifestUrl =
        "https://raw.githubusercontent.com/AghaJ0n/MobileConnector-Releases/main/stable.json";

    private static readonly ConditionalWeakTable<Form, GitHubUpdateController> Instances = new();
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly Form _form;
    private readonly CancellationTokenSource _lifetime = new();
    private LinkLabel? _updateLink;
    private bool _checking;

    private GitHubUpdateController(Form form)
    {
        _form = form;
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

            TableLayoutPanel.SetColumn(advanced, 3);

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
            UpdateManifest manifest = await FetchManifestAsync(_lifetime.Token);
            Version current = ParseVersion(Application.ProductVersion);
            Version latest = ParseVersion(manifest.Version);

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

            DialogResult answer = AppDialog.Show(
                _form,
                "نسخه جدید آماده است",
                $"MobileConnector {manifest.Version} آماده دانلود است.\n" +
                "فایل Setup از GitHub دریافت می‌شود و قبل از اجرا SHA-256 آن بررسی خواهد شد." +
                (string.IsNullOrWhiteSpace(manifest.Notes) ? string.Empty : $"\n\n{manifest.Notes}"),
                AppDialogKind.Information,
                "دانلود و نصب",
                "بعداً",
                DialogResult.OK,
                DialogResult.Cancel);

            if (answer != DialogResult.OK)
                return;

            string setupPath = await DownloadVerifiedSetupAsync(manifest, _lifetime.Token);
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
                    "سرور عمومی به‌روزرسانی GitHub هنوز در دسترس نیست یا اینترنت قطع است.\n" +
                    Friendly(ex.Message),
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

    private async Task<UpdateManifest> FetchManifestAsync(CancellationToken cancellationToken)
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
        string? notes = root.TryGetProperty("notes", out var notesNode) && notesNode.ValueKind == JsonValueKind.String
            ? notesNode.GetString()
            : null;

        _ = ParseVersion(version);
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out Uri? downloadUri) ||
            !downloadUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !IsAllowedGitHubHost(downloadUri.Host))
            throw new InvalidOperationException("آدرس دانلود Update معتبر نیست.");

        if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
            throw new InvalidOperationException("SHA-256 نسخه جدید معتبر نیست.");

        return new UpdateManifest(version, downloadUrl, sha256, notes);
    }

    private async Task<string> DownloadVerifiedSetupAsync(
        UpdateManifest manifest,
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

        using var progress = CreateProgressDialog(manifest.Version);
        progress.Show(_form);
        progress.Refresh();

        try
        {
            using var response = await Http.GetAsync(
                manifest.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                1024 * 128,
                useAsync: true))
            {
                await source.CopyToAsync(target, cancellationToken);
            }

            string actual = await Sha256Async(tempPath, cancellationToken);
            if (!actual.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(tempPath);
                throw new InvalidOperationException(
                    "SHA-256 فایل دانلودشده با نسخه منتشرشده در GitHub مطابقت ندارد؛ نصب متوقف شد.");
            }

            File.Move(tempPath, finalPath, true);
            return finalPath;
        }
        finally
        {
            if (!progress.IsDisposed) progress.Close();
        }
    }

    private Form CreateProgressDialog(string version)
    {
        var dialog = new Form
        {
            Text = "MobileConnector | به‌روزرسانی",
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(520, 170),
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
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = $"در حال دانلود MobileConnector {version}…",
            ForeColor = Color.FromArgb(20, 32, 49),
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight
        }, 0, 0);

        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "بعد از دانلود، صحت فایل بررسی می‌شود.",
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
        if (!root.TryGetProperty(property, out var node) || node.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException($"فیلد {property} در manifest آپدیت وجود ندارد.");

        string? value = node.GetString();
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"فیلد {property} در manifest آپدیت خالی است.");

        return value;
    }

    private static bool IsAllowedGitHubHost(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);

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
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileConnector-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    private static string Friendly(string? message) =>
        string.IsNullOrWhiteSpace(message)
            ? "جزئیات بیشتری دریافت نشد."
            : message.Replace("\r", " ").Replace("\n", " ").Trim();

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private sealed record UpdateManifest(
        string Version,
        string DownloadUrl,
        string Sha256,
        string? Notes);
}
