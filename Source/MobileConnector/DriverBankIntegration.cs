using System.Diagnostics;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MRR.MobileConnector;

internal enum DriverHealth { Ready, NeedsDriver, UsbDebuggingNeeded, Unknown }

internal sealed record OemDownload(
    string Vendor,
    string Version,
    string Url,
    string FileName,
    string ArchiveKind,
    string InstallMode,
    string Sha256,
    string? InstallerRelativePath,
    string InstallerSha256,
    string ExpectedSignerContains,
    bool CacheAfterDownload);

internal sealed record DriverAutoRule(
    string Id,
    string Vendor,
    string PackageVendor,
    string[] VendorIds,
    string[] ProductIds,
    string[] NameContains,
    bool AllowVendorOnlyWhenDriverMissing,
    bool AutoInstall);

internal sealed record UsbPhone(
    string InstanceId,
    string Name,
    string Manufacturer,
    string DeviceDescription,
    string Status,
    int ProblemCode,
    string? Vid,
    string? Pid,
    string? Vendor,
    string? OfficialUrl,
    DriverHealth Health,
    string? OfflinePackage,
    OemDownload? DirectDownload,
    string? AutoRuleId,
    bool AutoInstall)
{
    public string UsbId => Vid is null ? "USB ID نامشخص" : Pid is null ? $"VID_{Vid}" : $"VID_{Vid} / PID_{Pid}";
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? DeviceDescription : Name;
}

internal sealed class DriverBankService
{
    private static readonly Regex IdRx = new(@"VID_([0-9A-F]{4})(?:&PID_([0-9A-F]{4}))?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "DriverBank");
    private readonly Dictionary<string, string> _vendors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _urls = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OemDownload> _downloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DriverAutoRule> _rules = new();

    public string Version { get; private set; } = "unknown";

    public DriverBankService()
    {
        LoadCatalog();
        LoadSources();
        LoadRules();
    }

    public async Task<IReadOnlyList<UsbPhone>> ScanAsync(CancellationToken token = default)
    {
        const string ps = @"
$ErrorActionPreference='SilentlyContinue'
function P([string]$id,[string]$key) {
  $v=Get-PnpDeviceProperty -InstanceId $id -KeyName $key -ErrorAction SilentlyContinue
  if($null -ne $v -and $null -ne $v.Data){ return [string]$v.Data }
  return ''
}
@((Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USB\VID_*' }) | ForEach-Object {
  $p=Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName 'DEVPKEY_Device_ProblemCode' -ErrorAction SilentlyContinue
  $pc=0; if($null -ne $p -and $null -ne $p.Data){$pc=[int]$p.Data}
  [pscustomobject]@{
    InstanceId=[string]$_.InstanceId
    Name=[string]$_.FriendlyName
    Class=[string]$_.Class
    Status=[string]$_.Status
    ProblemCode=$pc
    Manufacturer=P $_.InstanceId 'DEVPKEY_Device_Manufacturer'
    BusDescription=P $_.InstanceId 'DEVPKEY_Device_BusReportedDeviceDesc'
    DeviceDescription=P $_.InstanceId 'DEVPKEY_Device_DeviceDesc'
  }
}) | ConvertTo-Json -Compress -Depth 4";

        string json = await RunPowerShellAsync(ps, token);
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<UsbPhone>();

        using var doc = JsonDocument.Parse(json);
        var nodes = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToArray()
            : new[] { doc.RootElement };
        var result = new List<UsbPhone>();

        foreach (var n in nodes)
        {
            string instance = Get(n, "InstanceId");
            string name = Get(n, "Name");
            string cls = Get(n, "Class");
            string status = Get(n, "Status");
            string manufacturer = Get(n, "Manufacturer");
            string busDescription = Get(n, "BusDescription");
            string deviceDescription = Get(n, "DeviceDescription");
            if (string.IsNullOrWhiteSpace(name)) name = busDescription;
            if (string.IsNullOrWhiteSpace(name)) name = deviceDescription;
            int problem = int.TryParse(Get(n, "ProblemCode"), out int value) ? value : 0;
            var match = IdRx.Match(instance);
            if (!match.Success) continue;

            string vid = match.Groups[1].Value.ToUpperInvariant();
            string? pid = match.Groups[2].Success ? match.Groups[2].Value.ToUpperInvariant() : null;
            _vendors.TryGetValue(vid, out string? vendor);

            string identityText = string.Join(" ", new[] { name, manufacturer, busDescription, deviceDescription });
            bool looksAndroid = vendor is not null ||
                                cls.Contains("Android", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("Android", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("ADB", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("MTP", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("Samsung", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("Galaxy", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("Xiaomi", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("Redmi", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("POCO", StringComparison.OrdinalIgnoreCase) ||
                                identityText.Contains("Pixel", StringComparison.OrdinalIgnoreCase);
            if (!looksAndroid) continue;

            bool adb = cls.Equals("AndroidUsbDeviceClass", StringComparison.OrdinalIgnoreCase) ||
                       identityText.Contains("ADB", StringComparison.OrdinalIgnoreCase);
            bool ok = problem == 0 && (status.Equals("OK", StringComparison.OrdinalIgnoreCase) ||
                                       status.Equals("Started", StringComparison.OrdinalIgnoreCase));
            DriverHealth health = adb && ok
                ? DriverHealth.Ready
                : (!ok || problem != 0)
                    ? DriverHealth.NeedsDriver
                    : !adb
                        ? DriverHealth.UsbDebuggingNeeded
                        : DriverHealth.Unknown;

            DriverAutoRule? rule = MatchRule(vid, pid, vendor, identityText, health);
            string packageVendor = rule?.PackageVendor ?? vendor ?? string.Empty;
            OemDownload? direct = !string.IsNullOrWhiteSpace(packageVendor) && _downloads.TryGetValue(packageVendor, out var download)
                ? download
                : null;
            string? officialUrl = vendor is not null && _urls.TryGetValue(vendor, out var foundUrl) ? foundUrl : null;
            if (string.IsNullOrWhiteSpace(officialUrl) && rule is not null && _urls.TryGetValue(rule.PackageVendor, out var packageUrl))
                officialUrl = packageUrl;
            string? offlinePackage = FindPackage(instance, vid, vendor);
            bool autoInstall = rule?.AutoInstall == true && direct is not null && health == DriverHealth.NeedsDriver;

            result.Add(new UsbPhone(
                instance,
                string.IsNullOrWhiteSpace(name) ? "Android USB device" : name,
                manufacturer,
                string.IsNullOrWhiteSpace(deviceDescription) ? busDescription : deviceDescription,
                status,
                problem,
                vid,
                pid,
                vendor,
                officialUrl,
                health,
                offlinePackage,
                direct,
                rule?.Id,
                autoInstall));
        }

        return result
            .OrderBy(x => x.Health == DriverHealth.NeedsDriver ? 0 : x.Health == DriverHealth.Ready ? 1 : 2)
            .ThenByDescending(x => x.AutoInstall)
            .ThenBy(x => x.Vendor)
            .ToArray();
    }

    public async Task InstallOfficialDownloadAsync(UsbPhone phone, CancellationToken token = default)
    {
        var source = phone.DirectDownload ?? throw new InvalidOperationException("برای این دستگاه مسیر دانلود مستقیم تأییدشده وجود ندارد.");
        await DriverBrokerClient.RequestRepairAsync(source.Vendor, token);
    }

    public async Task InstallOfflineAsync(UsbPhone phone, CancellationToken token = default)
    {
        if (phone.OfflinePackage is null) throw new InvalidOperationException("بسته آفلاین مناسب پیدا نشد.");
        string descriptorPath = Path.Combine(phone.OfflinePackage, "package.json");
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(descriptorPath, token));
        if (!doc.RootElement.TryGetProperty("redistributionApproved", out var approved) || approved.ValueKind != JsonValueKind.True)
            throw new InvalidOperationException("مجوز توزیع این بسته تأیید نشده است.");

        var infs = Directory.GetFiles(phone.OfflinePackage, "*.inf", SearchOption.AllDirectories);
        if (infs.Length == 0) throw new InvalidOperationException("INF در بسته درایور پیدا نشد.");
        foreach (string inf in infs)
        {
            token.ThrowIfCancellationRequested();
            using var p = StartElevated("pnputil.exe", new[] { "/add-driver", inf, "/install" });
            await p.WaitForExitAsync(token);
            if (p.ExitCode != 0) throw new InvalidOperationException($"نصب درایور با کد {p.ExitCode} متوقف شد.");
        }
    }

    public void OpenOfficial(UsbPhone phone)
    {
        if (!string.IsNullOrWhiteSpace(phone.OfficialUrl))
            Process.Start(new ProcessStartInfo(phone.OfficialUrl) { UseShellExecute = true });
    }

    private DriverAutoRule? MatchRule(string vid, string? pid, string? vendor, string identityText, DriverHealth health)
    {
        foreach (var rule in _rules)
        {
            if (rule.VendorIds.Length > 0 && !rule.VendorIds.Contains(vid, StringComparer.OrdinalIgnoreCase)) continue;
            if (rule.ProductIds.Length > 0 && (pid is null || !rule.ProductIds.Contains(pid, StringComparer.OrdinalIgnoreCase))) continue;

            bool vendorMatch = !string.IsNullOrWhiteSpace(vendor) && vendor.Equals(rule.Vendor, StringComparison.OrdinalIgnoreCase);
            bool nameMatch = rule.NameContains.Length == 0 || rule.NameContains.Any(x => identityText.Contains(x, StringComparison.OrdinalIgnoreCase));
            bool vendorFallback = rule.AllowVendorOnlyWhenDriverMissing && vendorMatch && health == DriverHealth.NeedsDriver;
            if ((vendorMatch || nameMatch) && (nameMatch || vendorFallback)) return rule;
        }
        return null;
    }

    private void LoadCatalog()
    {
        string path = Path.Combine(_root, "detection-catalog.json");
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Version = doc.RootElement.TryGetProperty("bankVersion", out var version) ? version.GetString() ?? "unknown" : "unknown";
        if (!doc.RootElement.TryGetProperty("vendorFallbacks", out var rows) || rows.ValueKind != JsonValueKind.Array) return;

        foreach (var row in rows.EnumerateArray())
        {
            string vendor = row.TryGetProperty("vendor", out var vn) ? vn.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(vendor) || !row.TryGetProperty("vendorIds", out var vids)) continue;
            foreach (var id in vids.EnumerateArray())
            {
                string? vid = id.GetString();
                if (!string.IsNullOrWhiteSpace(vid) && !_vendors.ContainsKey(vid)) _vendors[vid] = vendor;
            }
        }
    }

    private void LoadSources()
    {
        string path = Path.Combine(_root, "oem-sources.json");
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("sources", out var rows) || rows.ValueKind != JsonValueKind.Array) return;

        foreach (var row in rows.EnumerateArray())
        {
            string vendor = Text(row, "vendor");
            string url = Text(row, "officialUrl");
            if (!string.IsNullOrWhiteSpace(vendor) && !string.IsNullOrWhiteSpace(url)) _urls[vendor] = url;

            if (string.IsNullOrWhiteSpace(vendor) || !row.TryGetProperty("download", out var d) || d.ValueKind != JsonValueKind.Object) continue;
            if (!Text(d, "mode").Equals("end-user-direct", StringComparison.OrdinalIgnoreCase)) continue;

            string downloadUrl = Text(d, "url");
            string fileName = Text(d, "fileName");
            string archiveKind = Text(d, "archiveKind");
            string installMode = Text(d, "installMode");
            string version = Text(d, "version");
            string sha256 = Text(d, "sha256");
            string installerHash = Text(d, "installerSha256");
            string signer = Text(d, "expectedSignerContains");
            string? relative = d.TryGetProperty("installerRelativePath", out var rel) && rel.ValueKind == JsonValueKind.String ? rel.GetString() : null;
            bool cache = !d.TryGetProperty("cacheAfterDownload", out var cacheValue) || cacheValue.ValueKind == JsonValueKind.True;
            if (new[] { downloadUrl, fileName, archiveKind, installMode, version, sha256, installerHash, signer }.Any(string.IsNullOrWhiteSpace)) continue;

            _downloads[vendor] = new OemDownload(vendor, version, downloadUrl, fileName, archiveKind, installMode,
                sha256.ToLowerInvariant(), relative, installerHash.ToLowerInvariant(), signer, cache);
        }
    }

    private void LoadRules()
    {
        string path = Path.Combine(_root, "device-rules.json");
        if (!File.Exists(path)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("rules", out var rows) || rows.ValueKind != JsonValueKind.Array) return;
            foreach (var row in rows.EnumerateArray())
            {
                string id = Text(row, "id");
                string vendor = Text(row, "vendor");
                string packageVendor = Text(row, "packageVendor");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(vendor) || string.IsNullOrWhiteSpace(packageVendor)) continue;
                _rules.Add(new DriverAutoRule(
                    id, vendor, packageVendor,
                    Strings(row, "vendorIds"), Strings(row, "productIds"), Strings(row, "nameContains"),
                    Bool(row, "allowVendorOnlyWhenDriverMissing"), Bool(row, "autoInstall")));
            }
        }
        catch { }
    }

    private string? FindPackage(string instanceId, string vid, string? vendor)
    {
        string packages = Path.Combine(_root, "packages");
        if (!Directory.Exists(packages)) return null;

        foreach (string descriptor in Directory.GetFiles(packages, "package.json", SearchOption.AllDirectories))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(descriptor));
                var root = doc.RootElement;
                if (!root.TryGetProperty("redistributionApproved", out var approved) || approved.ValueKind != JsonValueKind.True) continue;
                if (vendor is not null && root.TryGetProperty("vendor", out var packageVendor) &&
                    !vendor.Equals(packageVendor.GetString(), StringComparison.OrdinalIgnoreCase)) continue;

                bool match = false;
                if (root.TryGetProperty("hardwareIds", out var ids) && ids.ValueKind == JsonValueKind.Array)
                    match = ids.EnumerateArray().Any(x => instanceId.StartsWith(x.GetString() ?? "#", StringComparison.OrdinalIgnoreCase));
                if (!match && root.TryGetProperty("vendorIds", out var vendorIds) && vendorIds.ValueKind == JsonValueKind.Array)
                    match = vendorIds.EnumerateArray().Any(x => vid.Equals(x.GetString(), StringComparison.OrdinalIgnoreCase));
                if (match) return Path.GetDirectoryName(descriptor);
            }
            catch { }
        }
        return null;
    }

    private static Process StartElevated(string fileName, IEnumerable<string> args)
    {
        string resolved = fileName.Equals("pnputil.exe", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "pnputil.exe")
            : fileName;
        var psi = new ProcessStartInfo
        {
            FileName = resolved,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        return Process.Start(psi) ?? throw new InvalidOperationException("اجرای نصب درایور ممکن نشد.");
    }

    private static async Task<string> RunPowerShellAsync(string script, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell اجرا نشد.");
        string output = await process.StandardOutput.ReadToEndAsync(token);
        string error = await process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "بررسی USB ناموفق بود." : error.Trim());
        return output.Trim();
    }

    private static string Get(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : "";

    private static string Text(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static bool Bool(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string[] Strings(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray()
            : Array.Empty<string>();
}

internal static class DriverBankBootstrap
{
    private static readonly HashSet<string> Prompted = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AutoAttempted = new(StringComparer.OrdinalIgnoreCase);
    private static DriverBankService? _bank;
    private static System.Windows.Forms.Timer? _timer;
    private static bool _attached;
    private static bool _busy;

    [ModuleInitializer]
    internal static void Init() => Application.Idle += AttachWhenReady;

    private static void AttachWhenReady(object? sender, EventArgs e)
    {
        if (_attached) return;
        var form = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        if (form is null || !form.IsHandleCreated) return;

        _attached = true;
        Application.Idle -= AttachWhenReady;
        _bank = new DriverBankService();
        AddButton(form);
        _timer = new System.Windows.Forms.Timer { Interval = 5000 };
        _timer.Tick += async (_, _) => await Poll(form);
        _timer.Start();
        form.FormClosed += (_, _) => { _timer?.Stop(); _timer?.Dispose(); };
    }

    private static void AddButton(MainForm form)
    {
        var panel = Walk(form).OfType<TableLayoutPanel>().FirstOrDefault(x =>
            x.Controls.OfType<Button>().Any(b => b.Text.Contains("عیب‌یابی")) &&
            x.Controls.OfType<Button>().Any(b => b.Text.Contains("تنظیمات")));
        if (panel is null || panel.Controls.OfType<Button>().Any(b => b.Text.Contains("درایور USB"))) return;

        panel.ColumnCount = 4;
        panel.ColumnStyles.Clear();
        for (int i = 0; i < 4; i++) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));

        var button = new Button
        {
            Text = "درایور USB",
            Dock = DockStyle.Fill,
            Margin = new Padding(6, 3, 6, 3),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(235, 241, 255),
            ForeColor = Color.FromArgb(37, 99, 235),
            Font = new Font("Segoe UI", 10, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += async (_, _) => await Show(form, null);
        panel.Controls.Add(button, 3, 0);
    }

    private static IEnumerable<Control> Walk(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in Walk(child)) yield return nested;
        }
    }

    private static async Task Poll(MainForm form)
    {
        if (_busy || _bank is null || form.IsDisposed || !form.Visible) return;
        try
        {
            _busy = true;
            var phones = await _bank.ScanAsync();
            var automatic = phones.FirstOrDefault(x =>
                x.Health == DriverHealth.NeedsDriver && x.AutoInstall && x.DirectDownload is not null && !AutoAttempted.Contains(x.InstanceId));

            if (automatic is not null)
            {
                AutoAttempted.Add(automatic.InstanceId);
                try
                {
                    await _bank.InstallOfficialDownloadAsync(automatic);
                    MessageBox.Show(form,
                        $"درایور رسمی {automatic.DirectDownload!.Vendor} در پس‌زمینه دانلود، بررسی و نصب شد.\n\n{automatic.DisplayName}\n{automatic.UsbId}\n\nهیچ UAC دوم یا پنجره نصب سازنده باز نشد.",
                        $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(form,
                        "نصب خودکار برای این گوشی کامل نشد. هیچ درایور تأییدنشده‌ای نصب نشد.\n\n" + ex.Message,
                        "Driver Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            var bad = phones.FirstOrDefault(x => x.Health == DriverHealth.NeedsDriver && !Prompted.Contains(x.InstanceId));
            if (bad is null) return;

            Prompted.Add(bad.InstanceId);
            if (MessageBox.Show(form,
                    $"گوشی {bad.Vendor ?? "Android"} شناسایی شد ولی درایور USB مشکل دارد.\n\n{bad.DisplayName}\n{bad.UsbId}\n\nDriver Manager باز شود؟",
                    $"Driver Bank v{_bank.Version}",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1,
                    MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading) == DialogResult.Yes)
                await Show(form, bad.InstanceId);
        }
        catch { }
        finally { _busy = false; }
    }

    private static async Task Show(MainForm form, string? preferred)
    {
        if (_bank is null) return;
        try
        {
            var phones = await _bank.ScanAsync();
            if (phones.Count == 0)
            {
                MessageBox.Show(form, "هیچ گوشی Android روی USB پیدا نشد. کابل داده را وصل کن و دوباره بررسی کن.",
                    $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var phone = preferred is null
                ? phones.First()
                : phones.FirstOrDefault(x => x.InstanceId.Equals(preferred, StringComparison.OrdinalIgnoreCase)) ?? phones.First();
            string vendor = phone.Vendor ?? "Android";

            if (phone.Health == DriverHealth.Ready)
            {
                MessageBox.Show(form,
                    $"{vendor} شناسایی شد و درایور USB/ADB سالم است.\n\n{phone.DisplayName}\n{phone.UsbId}",
                    $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (phone.Health == DriverHealth.UsbDebuggingNeeded)
            {
                MessageBox.Show(form,
                    $"گوشی {vendor} روی USB دیده می‌شود، ولی رابط ADB فعال نیست.\n\nUSB debugging را روشن کن، قفل گوشی را باز نگه دار و Allow USB debugging را تأیید کن. اگر بعد از این کار رابط ADB با خطای Driver ظاهر شد، Driver Manager بسته مناسب را انتخاب می‌کند.",
                    $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (phone.Health == DriverHealth.NeedsDriver && phone.OfflinePackage is not null)
            {
                if (MessageBox.Show(form,
                        $"برای {vendor} یک درایور آفلاین امضاشده و دارای مجوز توزیع پیدا شد. فقط همین بسته نصب شود؟\n\n{phone.DisplayName}\n{phone.UsbId}",
                        $"Driver Bank v{_bank.Version}", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                await _bank.InstallOfflineAsync(phone);
                MessageBox.Show(form, "درایور آفلاین نصب شد.", "Driver Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (phone.Health == DriverHealth.NeedsDriver && phone.DirectDownload is not null)
            {
                var source = phone.DirectDownload;
                string message =
                    $"برای {vendor} بسته رسمی تأییدشده پیدا شد.\n\nنسخه: {source.Version}\n{phone.DisplayName}\n{phone.UsbId}\n\n" +
                    "Driver Broker فایل را مستقیماً از منبع رسمی دریافت می‌کند، SHA-256 و امضای دیجیتال/CAT را بررسی می‌کند و نصب را با سرویس SYSTEM انجام می‌دهد. " +
                    "در زمان نصب هیچ UAC دوم و هیچ Wizard یا پنجره Installer سازنده نمایش داده نمی‌شود.\n\nدانلود و نصب انجام شود؟";

                if (MessageBox.Show(form, message, $"Driver Bank v{_bank.Version}",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button1, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading) != DialogResult.Yes) return;

                await _bank.InstallOfficialDownloadAsync(phone);
                MessageBox.Show(form,
                    "درایور رسمی در پس‌زمینه نصب شد و Windows Driver Store/USB دوباره اسکن شد.",
                    "Driver Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string text =
                $"{vendor} شناسایی شد، اما هنوز بسته دانلود مستقیم تأییدشده برای این دستگاه داخل Driver Bank وجود ندارد.\n\n" +
                "MobileConnector درایور ناشناخته، دستکاری‌شده یا unsigned نصب نمی‌کند.";
            if (!string.IsNullOrWhiteSpace(phone.OfficialUrl) &&
                MessageBox.Show(form, text + "\n\nصفحه رسمی سازنده باز شود؟", $"Driver Bank v{_bank.Version}",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                _bank.OpenOfficial(phone);
            else if (string.IsNullOrWhiteSpace(phone.OfficialUrl))
                MessageBox.Show(form, text, $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            MessageBox.Show(form, "عملیات نصب درایور لغو شد.", "Driver Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(form, "Driver Manager نتوانست عملیات را کامل کند:\n\n" + ex.Message,
                "Driver Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
