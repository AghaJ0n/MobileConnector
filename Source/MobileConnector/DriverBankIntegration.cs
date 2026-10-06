using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Drawing;

namespace MRR.MobileConnector;

internal enum DriverHealth { Ready, NeedsDriver, UsbDebuggingNeeded, Unknown }

internal sealed record UsbPhone(
    string InstanceId,
    string Name,
    string Status,
    int ProblemCode,
    string? Vid,
    string? Pid,
    string? Vendor,
    string? OfficialUrl,
    DriverHealth Health,
    string? OfflinePackage)
{
    public string UsbId => Vid is null ? "USB ID نامشخص" : Pid is null ? $"VID_{Vid}" : $"VID_{Vid} / PID_{Pid}";
}

internal sealed class DriverBankService
{
    private static readonly Regex IdRx = new(@"VID_([0-9A-F]{4})(?:&PID_([0-9A-F]{4}))?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "DriverBank");
    private readonly Dictionary<string, string> _vendors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _urls = new(StringComparer.OrdinalIgnoreCase);
    public string Version { get; private set; } = "unknown";

    public DriverBankService()
    {
        LoadCatalog();
        LoadSources();
    }

    public async Task<IReadOnlyList<UsbPhone>> ScanAsync(CancellationToken token = default)
    {
        const string ps = @"
$ErrorActionPreference='SilentlyContinue'
@((Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USB\VID_*' }) | ForEach-Object {
  $h=Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName 'DEVPKEY_Device_HardwareIds' -ErrorAction SilentlyContinue
  $p=Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName 'DEVPKEY_Device_ProblemCode' -ErrorAction SilentlyContinue
  $pc=0; if($null -ne $p -and $null -ne $p.Data){$pc=[int]$p.Data}
  [pscustomobject]@{InstanceId=[string]$_.InstanceId;Name=[string]$_.FriendlyName;Class=[string]$_.Class;Status=[string]$_.Status;ProblemCode=$pc;HardwareIds=@($h.Data)}
}) | ConvertTo-Json -Compress -Depth 4";

        string json = await RunPowerShellAsync(ps, token);
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<UsbPhone>();
        using var doc = JsonDocument.Parse(json);
        var nodes = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToArray() : new[] { doc.RootElement };
        var result = new List<UsbPhone>();

        foreach (var n in nodes)
        {
            string instance = Get(n, "InstanceId");
            string name = Get(n, "Name");
            string cls = Get(n, "Class");
            string status = Get(n, "Status");
            int problem = int.TryParse(Get(n, "ProblemCode"), out int value) ? value : 0;
            var m = IdRx.Match(instance);
            if (!m.Success) continue;
            string vid = m.Groups[1].Value.ToUpperInvariant();
            string? pid = m.Groups[2].Success ? m.Groups[2].Value.ToUpperInvariant() : null;
            _vendors.TryGetValue(vid, out string? vendor);
            bool looksAndroid = vendor is not null || cls.Contains("Android", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("Android", StringComparison.OrdinalIgnoreCase) || name.Contains("ADB", StringComparison.OrdinalIgnoreCase) ||
                                name.Contains("MTP", StringComparison.OrdinalIgnoreCase);
            if (!looksAndroid) continue;

            bool adb = cls.Equals("AndroidUsbDeviceClass", StringComparison.OrdinalIgnoreCase) || name.Contains("ADB", StringComparison.OrdinalIgnoreCase);
            bool ok = problem == 0 && (status.Equals("OK", StringComparison.OrdinalIgnoreCase) || status.Equals("Started", StringComparison.OrdinalIgnoreCase));
            DriverHealth health = adb && ok ? DriverHealth.Ready : !ok || problem != 0 ? DriverHealth.NeedsDriver : !adb ? DriverHealth.UsbDebuggingNeeded : DriverHealth.Unknown;
            string? url = vendor is not null && _urls.TryGetValue(vendor, out var foundUrl) ? foundUrl : null;
            string? package = FindPackage(instance, vid, vendor);
            result.Add(new UsbPhone(instance, string.IsNullOrWhiteSpace(name) ? "Android USB device" : name, status, problem, vid, pid, vendor, url, health, package));
        }

        return result.OrderBy(x => x.Health == DriverHealth.NeedsDriver ? 0 : x.Health == DriverHealth.Ready ? 1 : 2).ToArray();
    }

    public async Task InstallAsync(UsbPhone phone, CancellationToken token = default)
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
            var p = StartElevatedPnP("/add-driver", inf, "/install");
            await p.WaitForExitAsync(token);
            if (p.ExitCode != 0) throw new InvalidOperationException($"نصب درایور با کد {p.ExitCode} متوقف شد.");
        }
        var scan = StartElevatedPnP("/scan-devices");
        await scan.WaitForExitAsync(token);
    }

    public void OpenOfficial(UsbPhone phone)
    {
        if (!string.IsNullOrWhiteSpace(phone.OfficialUrl)) Process.Start(new ProcessStartInfo(phone.OfficialUrl) { UseShellExecute = true });
    }

    private void LoadCatalog()
    {
        string path = Path.Combine(_root, "detection-catalog.json");
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Version = doc.RootElement.TryGetProperty("bankVersion", out var v) ? v.GetString() ?? "unknown" : "unknown";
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
            string vendor = row.TryGetProperty("vendor", out var v) ? v.GetString() ?? "" : "";
            string url = row.TryGetProperty("officialUrl", out var u) ? u.GetString() ?? "" : "";
            if (!string.IsNullOrWhiteSpace(vendor) && !string.IsNullOrWhiteSpace(url)) _urls[vendor] = url;
        }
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
                var r = doc.RootElement;
                if (!r.TryGetProperty("redistributionApproved", out var a) || a.ValueKind != JsonValueKind.True) continue;
                if (vendor is not null && r.TryGetProperty("vendor", out var pv) && !vendor.Equals(pv.GetString(), StringComparison.OrdinalIgnoreCase)) continue;
                bool match = false;
                if (r.TryGetProperty("hardwareIds", out var ids) && ids.ValueKind == JsonValueKind.Array)
                    match = ids.EnumerateArray().Any(x => instanceId.StartsWith(x.GetString() ?? "#", StringComparison.OrdinalIgnoreCase));
                if (!match && r.TryGetProperty("vendorIds", out var vendorIds) && vendorIds.ValueKind == JsonValueKind.Array)
                    match = vendorIds.EnumerateArray().Any(x => vid.Equals(x.GetString(), StringComparison.OrdinalIgnoreCase));
                if (match) return Path.GetDirectoryName(descriptor);
            }
            catch { }
        }
        return null;
    }

    private static Process StartElevatedPnP(params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "pnputil.exe"),
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        return Process.Start(psi) ?? throw new InvalidOperationException("pnputil اجرا نشد.");
    }

    private static async Task<string> RunPowerShellAsync(string script, CancellationToken token)
    {
        var psi = new ProcessStartInfo { FileName = "powershell.exe", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script }) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell اجرا نشد.");
        string output = await p.StandardOutput.ReadToEndAsync(token);
        string error = await p.StandardError.ReadToEndAsync(token);
        await p.WaitForExitAsync(token);
        if (p.ExitCode != 0 && string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "بررسی USB ناموفق بود." : error.Trim());
        return output.Trim();
    }

    private static string Get(JsonElement node, string name) => node.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : "";
}

internal static class DriverBankBootstrap
{
    private static readonly HashSet<string> Prompted = new(StringComparer.OrdinalIgnoreCase);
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
            x.Controls.OfType<Button>().Any(b => b.Text.Contains("عیب‌یابی")) && x.Controls.OfType<Button>().Any(b => b.Text.Contains("تنظیمات")));
        if (panel is null || panel.Controls.OfType<Button>().Any(b => b.Text.Contains("درایور USB"))) return;
        panel.ColumnCount = 4;
        panel.ColumnStyles.Clear();
        for (int i = 0; i < 4; i++) panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        var button = new Button
        {
            Text = "درایور USB", Dock = DockStyle.Fill, Margin = new Padding(6, 3, 6, 3), FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(235, 241, 255), ForeColor = Color.FromArgb(37, 99, 235), Font = new Font("Segoe UI", 10, FontStyle.Bold), Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += async (_, _) => await Show(form, null);
        panel.Controls.Add(button, 3, 0);
    }

    private static IEnumerable<Control> Walk(Control root)
    {
        foreach (Control c in root.Controls) { yield return c; foreach (var n in Walk(c)) yield return n; }
    }

    private static async Task Poll(MainForm form)
    {
        if (_busy || _bank is null || form.IsDisposed || !form.Visible) return;
        try
        {
            _busy = true;
            var phones = await _bank.ScanAsync();
            var bad = phones.FirstOrDefault(x => x.Health == DriverHealth.NeedsDriver && !Prompted.Contains(x.InstanceId));
            if (bad is null) return;
            Prompted.Add(bad.InstanceId);
            if (MessageBox.Show(form, $"گوشی {bad.Vendor ?? "Android"} شناسایی شد ولی درایور USB مشکل دارد.\n\n{bad.Name}\n{bad.UsbId}\n\nDriver Manager باز شود؟",
                $"Driver Bank v{_bank.Version}", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading) == DialogResult.Yes)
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
                MessageBox.Show(form, "هیچ گوشی Android روی USB پیدا نشد. کابل داده را وصل کن و دوباره بررسی کن.", $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var phone = preferred is null ? phones.First() : phones.FirstOrDefault(x => x.InstanceId.Equals(preferred, StringComparison.OrdinalIgnoreCase)) ?? phones.First();
            string vendor = phone.Vendor ?? "Android";
            if (phone.Health == DriverHealth.Ready)
            {
                MessageBox.Show(form, $"{vendor} شناسایی شد و درایور USB/ADB سالم است.\n\n{phone.Name}\n{phone.UsbId}", $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (phone.Health == DriverHealth.UsbDebuggingNeeded)
            {
                MessageBox.Show(form, $"گوشی {vendor} روی USB دیده می‌شود، ولی ADB هنوز فعال نیست.\n\nUSB debugging را روشن کن، قفل گوشی را باز نگه دار و Allow USB debugging را تأیید کن.", $"Driver Bank v{_bank.Version}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (phone.Health == DriverHealth.NeedsDriver && phone.OfflinePackage is not null)
            {
                if (MessageBox.Show(form, $"برای {vendor} یک درایور آفلاین امضاشده و تأییدشده پیدا شد. فقط همین بسته نصب شود؟\n\n{phone.Name}\n{phone.UsbId}",
                    $"Driver Bank v{_bank.Version}", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                await _bank.InstallAsync(phone);
                MessageBox.Show(form, "درایور نصب شد و USB دوباره اسکن شد. کابل را یک بار جدا و وصل کن و اتصال USB را دوباره بزن.", "Driver Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string text = $"{vendor} شناسایی شد، اما بسته آفلاین دارای مجوز توزیع برای این دستگاه هنوز داخل بانک نیست.\n\nMobileConnector درایور ناشناخته یا unsigned نصب نمی‌کند.";
            if (!string.IsNullOrWhiteSpace(phone.OfficialUrl) && MessageBox.Show(form, text + "\n\nصفحه رسمی سازنده باز شود؟", $"Driver Bank v{_bank.Version}", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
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
            MessageBox.Show(form, "Driver Manager نتوانست عملیات را کامل کند:\n\n" + ex.Message, "Driver Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
