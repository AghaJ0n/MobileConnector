using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MRR.MobileConnector;

internal sealed record BrokerStatus(string State, string? Vendor, string Message, DateTime UpdatedAtUtc);

internal static class DriverBrokerService
{
    internal const string ServiceName = "MobileConnectorDriverBroker";
    private const string DisplayName = "MobileConnector Driver Broker";
    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceStopped = 0x00000001;
    private const uint ServiceStartPending = 0x00000002;
    private const uint ServiceStopPending = 0x00000003;
    private const uint ServiceRunning = 0x00000004;
    private const uint ServiceAcceptStop = 0x00000001;
    private const uint ControlStop = 0x00000001;
    private const uint ControlRepairAuto = 128;
    private const uint ControlRepairGoogle = 129;
    private const uint ControlRepairSamsung = 130;
    private const uint ControlRepairXiaomi = 131;

    private static readonly ManualResetEventSlim StopEvent = new(false);
    private static readonly SemaphoreSlim RepairGate = new(1, 1);
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly ServiceMainDelegate ServiceMainRoot = ServiceMain;
    private static readonly HandlerExDelegate HandlerRoot = HandlerEx;
    private static IntPtr _statusHandle;
    private static SERVICE_STATUS _status;

    private static string BrokerRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "MobileConnector", "DriverBroker");

    internal static string StatusPath => Path.Combine(BrokerRoot, "status.json");

    internal static void Run()
    {
        var table = new[]
        {
            new SERVICE_TABLE_ENTRY { ServiceName = ServiceName, ServiceMain = ServiceMainRoot },
            new SERVICE_TABLE_ENTRY { ServiceName = null, ServiceMain = null }
        };

        if (!StartServiceCtrlDispatcher(table))
            Environment.ExitCode = Marshal.GetLastWin32Error();
    }

    internal static int InstallOrUpdate()
    {
        try
        {
            Directory.CreateDirectory(BrokerRoot);
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("مسیر MobileConnector پیدا نشد.");
            string binPath = $"\"{exe}\" --driver-broker-service";

            RunSc(false, "stop", ServiceName);
            Thread.Sleep(400);
            RunSc(false, "delete", ServiceName);
            Thread.Sleep(400);

            RunSc(true, "create", ServiceName,
                "binPath=", binPath,
                "start=", "auto",
                "DisplayName=", DisplayName);
            RunSc(true, "description", ServiceName,
                "Installs only pinned and signature-verified Android USB drivers selected by MobileConnector.");

            // SYSTEM and Administrators keep full control. Authenticated users may only query/start
            // the service and send user-defined controls. They cannot change configuration or stop it.
            const string sddl = "D:(A;;CCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;LCRPCR;;;AU)";
            RunSc(true, "sdset", ServiceName, sddl);
            RunSc(true, "start", ServiceName);
            return 0;
        }
        catch
        {
            return 1;
        }
    }

    internal static int Uninstall()
    {
        try
        {
            RunSc(false, "stop", ServiceName);
            Thread.Sleep(800);
            RunSc(false, "delete", ServiceName);
            return 0;
        }
        catch
        {
            return 1;
        }
    }

    private static void ServiceMain(uint argc, IntPtr argv)
    {
        _statusHandle = RegisterServiceCtrlHandlerEx(ServiceName, HandlerRoot, IntPtr.Zero);
        if (_statusHandle == IntPtr.Zero) return;

        SetState(ServiceStartPending, 0, 3000);
        Directory.CreateDirectory(BrokerRoot);
        WriteStatus(new BrokerStatus("idle", null, "Driver Broker آماده است.", DateTime.UtcNow));
        SetState(ServiceRunning, ServiceAcceptStop, 0);

        StopEvent.Wait();
        SetState(ServiceStopped, 0, 0);
    }

    private static uint HandlerEx(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        if (control == ControlStop)
        {
            SetState(ServiceStopPending, 0, 3000);
            StopEvent.Set();
            return 0;
        }

        string? vendor = control switch
        {
            ControlRepairGoogle => "Google",
            ControlRepairSamsung => "Samsung",
            ControlRepairXiaomi => "Xiaomi",
            ControlRepairAuto => null,
            _ => "__ignore__"
        };

        if (vendor != "__ignore__")
        {
            _ = Task.Run(() => RepairKnownDriverAsync(vendor));
            return 0;
        }

        return 120; // ERROR_CALL_NOT_IMPLEMENTED
    }

    private static async Task RepairKnownDriverAsync(string? requestedVendor)
    {
        if (!await RepairGate.WaitAsync(0))
        {
            WriteStatus(new BrokerStatus("busy", requestedVendor, "یک نصب درایور دیگر در حال انجام است.", DateTime.UtcNow));
            return;
        }

        try
        {
            string vendor = requestedVendor ?? await DetectKnownVendorAsync();
            if (string.IsNullOrWhiteSpace(vendor))
                throw new InvalidOperationException("گوشی پشتیبانی‌شده‌ای برای تعمیر درایور پیدا نشد.");

            if (!await IsVendorDevicePresentAsync(vendor))
                throw new InvalidOperationException($"دستگاه {vendor} روی USB پیدا نشد؛ نصب انجام نشد.");

            WriteStatus(new BrokerStatus("working", vendor, "در حال دریافت و نصب درایور رسمی…", DateTime.UtcNow));
            BrokerPackage package = LoadPackage(vendor);
            await DownloadAndInstallAsync(package);
            await RunHiddenAsync(SystemPnPUtil(), new[] { "/scan-devices" }, TimeSpan.FromSeconds(45));
            WriteStatus(new BrokerStatus("success", vendor, "درایور رسمی در پس‌زمینه نصب شد.", DateTime.UtcNow));
        }
        catch (Exception ex)
        {
            WriteStatus(new BrokerStatus("error", requestedVendor, ex.Message, DateTime.UtcNow));
        }
        finally
        {
            RepairGate.Release();
        }
    }

    private static async Task<string> DetectKnownVendorAsync()
    {
        foreach (string vendor in new[] { "Google", "Samsung", "Xiaomi" })
            if (await IsVendorDevicePresentAsync(vendor)) return vendor;
        return string.Empty;
    }

    private static async Task<bool> IsVendorDevicePresentAsync(string vendor)
    {
        string vid = vendor switch
        {
            "Google" => "18D1",
            "Samsung" => "04E8",
            "Xiaomi" => "2717",
            _ => ""
        };
        if (vid.Length == 0) return false;

        string script = "$d=Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | " +
                        $"Where-Object {{ $_.InstanceId -like 'USB\\VID_{vid}*' }} | Select-Object -First 1; " +
                        "if($null -ne $d){[Console]::Write('1')}";
        string output = await RunPowerShellAsync(script, CancellationToken.None);
        return output.Trim() == "1";
    }

    private sealed record BrokerPackage(
        string Vendor,
        string Url,
        string FileName,
        string ArchiveKind,
        string InstallMode,
        string Version,
        string Sha256,
        string? InstallerRelativePath,
        string InstallerSha256,
        string ExpectedSignerContains);

    private static BrokerPackage LoadPackage(string vendor)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "DriverBank", "oem-sources.json");
        if (!File.Exists(path)) throw new InvalidOperationException("Driver Bank روی سیستم پیدا نشد.");

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var row in doc.RootElement.GetProperty("sources").EnumerateArray())
        {
            string rowVendor = Text(row, "vendor");
            if (!rowVendor.Equals(vendor, StringComparison.OrdinalIgnoreCase)) continue;
            if (!row.TryGetProperty("download", out var d) || d.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"برای {vendor} بسته مستقیم تأییدشده وجود ندارد.");

            var p = new BrokerPackage(
                vendor,
                Text(d, "url"),
                Text(d, "fileName"),
                Text(d, "archiveKind"),
                Text(d, "installMode"),
                Text(d, "version"),
                Text(d, "sha256").ToLowerInvariant(),
                d.TryGetProperty("installerRelativePath", out var rel) && rel.ValueKind == JsonValueKind.String ? rel.GetString() : null,
                Text(d, "installerSha256").ToLowerInvariant(),
                Text(d, "expectedSignerContains"));

            if (new[] { p.Url, p.FileName, p.ArchiveKind, p.InstallMode, p.Version, p.Sha256, p.InstallerSha256, p.ExpectedSignerContains }
                .Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException($"اطلاعات بسته {vendor} ناقص است.");
            return p;
        }
        throw new InvalidOperationException($"{vendor} در Driver Bank پیدا نشد.");
    }

    private static async Task DownloadAndInstallAsync(BrokerPackage package)
    {
        string safeVendor = Regex.Replace(package.Vendor, @"[^A-Za-z0-9._-]", "_");
        string cacheRoot = Path.Combine(BrokerRoot, "Cache", safeVendor, package.Version);
        Directory.CreateDirectory(cacheRoot);
        string packagePath = Path.Combine(cacheRoot, package.FileName);

        if (!File.Exists(packagePath) || !HashMatches(packagePath, package.Sha256))
        {
            string temp = packagePath + ".download";
            TryDelete(temp);
            using var response = await Http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using (var input = await response.Content.ReadAsStreamAsync())
            await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
                await input.CopyToAsync(output);

            if (!HashMatches(temp, package.Sha256))
            {
                TryDelete(temp);
                throw new InvalidOperationException("SHA-256 بسته رسمی تغییر کرده است؛ نصب برای امنیت متوقف شد.");
            }
            File.Move(temp, packagePath, true);
        }

        if (package.InstallMode.Equals("signed-inf", StringComparison.OrdinalIgnoreCase))
        {
            if (!package.ArchiveKind.Contains("zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("فرمت بسته INF معتبر نیست.");

            string extractRoot = Path.Combine(cacheRoot, "extracted");
            if (Directory.Exists(extractRoot)) Directory.Delete(extractRoot, true);
            Directory.CreateDirectory(extractRoot);
            ZipFile.ExtractToDirectory(packagePath, extractRoot, true);

            string relative = package.InstallerRelativePath ?? throw new InvalidOperationException("مسیر INF مشخص نشده است.");
            string inf = Path.Combine(extractRoot, relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
            if (!File.Exists(inf)) throw new InvalidOperationException("INF تأییدشده داخل بسته پیدا نشد.");
            if (!HashMatches(inf, package.InstallerSha256))
                throw new InvalidOperationException("SHA-256 فایل INF تغییر کرده است؛ نصب متوقف شد.");

            string cat = ResolveCatalogForInf(inf);
            await VerifyAuthenticodeAsync(cat, package.ExpectedSignerContains);

            int exit = await RunHiddenAsync(SystemPnPUtil(), new[] { "/add-driver", inf, "/install" }, TimeSpan.FromMinutes(2));
            if (exit != 0) throw new InvalidOperationException($"Windows نصب INF رسمی را با کد {exit} متوقف کرد.");
            return;
        }

        if (package.InstallMode.Equals("silent-exe", StringComparison.OrdinalIgnoreCase))
        {
            if (!HashMatches(packagePath, package.InstallerSha256))
                throw new InvalidOperationException("SHA-256 نصب‌کننده رسمی تغییر کرده است؛ نصب متوقف شد.");
            await VerifyAuthenticodeAsync(packagePath, package.ExpectedSignerContains);
            int exit = await RunHiddenAsync(packagePath, new[] { "/S" }, TimeSpan.FromMinutes(3));
            if (exit != 0) throw new InvalidOperationException($"نصب بی‌صدای بسته رسمی با کد {exit} متوقف شد.");
            return;
        }

        throw new InvalidOperationException("روش نصب این بسته برای Driver Broker مجاز نیست.");
    }

    private static string ResolveCatalogForInf(string infPath)
    {
        string text = File.ReadAllText(infPath);
        string? catName = null;
        if (Environment.Is64BitOperatingSystem)
        {
            var amd64 = Regex.Match(text, @"(?im)^\s*CatalogFile\.NTamd64\s*=\s*([^;\r\n]+)");
            if (amd64.Success) catName = amd64.Groups[1].Value.Trim().Trim('"');
        }
        if (string.IsNullOrWhiteSpace(catName))
        {
            var generic = Regex.Match(text, @"(?im)^\s*CatalogFile(?:\.[^=\s]+)?\s*=\s*([^;\r\n]+)");
            if (generic.Success) catName = generic.Groups[1].Value.Trim().Trim('"');
        }
        if (string.IsNullOrWhiteSpace(catName)) throw new InvalidOperationException("CatalogFile داخل INF مشخص نشده است.");
        string cat = Path.Combine(Path.GetDirectoryName(infPath)!, catName);
        if (!File.Exists(cat)) throw new InvalidOperationException($"CAT امضاشده {catName} پیدا نشد.");
        return cat;
    }

    private static async Task VerifyAuthenticodeAsync(string path, string expectedSigner)
    {
        string escaped = path.Replace("'", "''");
        string script = "$s=Get-AuthenticodeSignature -LiteralPath '" + escaped + "'; " +
                        "$subject=''; if($null -ne $s.SignerCertificate){$subject=[string]$s.SignerCertificate.Subject}; " +
                        "[Console]::Write(([string]$s.Status)+'|'+$subject)";
        string result = await RunPowerShellAsync(script, CancellationToken.None);
        int split = result.IndexOf('|');
        string status = split >= 0 ? result[..split].Trim() : result.Trim();
        string signer = split >= 0 ? result[(split + 1)..].Trim() : string.Empty;
        if (!status.Equals("Valid", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"امضای دیجیتال درایور معتبر نیست ({status}).");
        if (!signer.Contains(expectedSigner, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("امضاکننده درایور با مقدار قفل‌شده Driver Bank مطابقت ندارد.");
    }

    private static async Task<string> RunPowerShellAsync(string script, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell اجرا نشد.");
        string output = await p.StandardOutput.ReadToEndAsync(token);
        string error = await p.StandardError.ReadToEndAsync(token);
        await p.WaitForExitAsync(token);
        if (p.ExitCode != 0 && string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "بررسی دستگاه ناموفق بود." : error.Trim());
        return output.Trim();
    }

    private static async Task<int> RunHiddenAsync(string fileName, IEnumerable<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"اجرای {Path.GetFileName(fileName)} ممکن نشد.");
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token);
            return p.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException($"{Path.GetFileName(fileName)} در زمان مجاز تمام نشد.");
        }
    }

    private static string SystemPnPUtil() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "pnputil.exe");

    private static bool HashMatches(string path, string expected)
    {
        if (!File.Exists(path) || string.IsNullOrWhiteSpace(expected)) return false;
        using var input = File.OpenRead(path);
        string actual = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        return actual.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MobileConnector/4.8.3 DriverBroker/1.6.0");
        return client;
    }

    private static string Text(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static void WriteStatus(BrokerStatus status)
    {
        try
        {
            Directory.CreateDirectory(BrokerRoot);
            string temp = StatusPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(status, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, StatusPath, true);
        }
        catch { }
    }

    private static void SetState(uint state, uint accepted, uint waitHint)
    {
        _status = new SERVICE_STATUS
        {
            ServiceType = ServiceWin32OwnProcess,
            CurrentState = state,
            ControlsAccepted = accepted,
            Win32ExitCode = 0,
            ServiceSpecificExitCode = 0,
            CheckPoint = 0,
            WaitHint = waitHint
        };
        if (_statusHandle != IntPtr.Zero) SetServiceStatus(_statusHandle, ref _status);
    }

    private static (int ExitCode, string Output) RunSc(bool throwOnError, params string[] args)
    {
        string sc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "sc.exe");
        var psi = new ProcessStartInfo
        {
            FileName = sc,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("sc.exe اجرا نشد.");
        string output = p.StandardOutput.ReadToEnd();
        string error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        string combined = (output + "\n" + error).Trim();
        if (throwOnError && p.ExitCode != 0)
            throw new InvalidOperationException($"sc.exe با کد {p.ExitCode} متوقف شد: {combined}");
        return (p.ExitCode, combined);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_TABLE_ENTRY
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? ServiceName;
        public ServiceMainDelegate? ServiceMain;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ServiceMainDelegate(uint argc, IntPtr argv);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint HandlerExDelegate(uint control, uint eventType, IntPtr eventData, IntPtr context);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceCtrlDispatcherW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceCtrlDispatcher([In] SERVICE_TABLE_ENTRY[] serviceTable);

    [DllImport("advapi32.dll", EntryPoint = "RegisterServiceCtrlHandlerExW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr RegisterServiceCtrlHandlerEx(string serviceName, HandlerExDelegate callback, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceStatus(IntPtr statusHandle, ref SERVICE_STATUS status);
}

internal static class DriverBrokerClient
{
    private const uint ControlAuto = 128;
    private const uint ControlGoogle = 129;
    private const uint ControlSamsung = 130;
    private const uint ControlXiaomi = 131;

    internal static async Task RequestRepairAsync(string vendor, CancellationToken token = default)
    {
        DateTime requestAt = DateTime.UtcNow;
        _ = await ScAsync(new[] { "start", DriverBrokerService.ServiceName }, token);

        uint control = vendor switch
        {
            "Google" => ControlGoogle,
            "Samsung" => ControlSamsung,
            "Xiaomi" => ControlXiaomi,
            _ => ControlAuto
        };

        (int ExitCode, string Output) result = (-1, "");
        for (int attempt = 0; attempt < 20; attempt++)
        {
            token.ThrowIfCancellationRequested();
            result = await ScAsync(new[] { "control", DriverBrokerService.ServiceName, control.ToString() }, token);
            if (result.ExitCode == 0) break;
            await Task.Delay(250, token);
        }
        if (result.ExitCode != 0)
            throw new InvalidOperationException("Driver Broker در دسترس نیست. Setup جدید MobileConnector را دوباره نصب کن.\n" + result.Output);

        DateTime deadline = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < deadline)
        {
            token.ThrowIfCancellationRequested();
            BrokerStatus? status = ReadStatus();
            if (status is not null && status.UpdatedAtUtc >= requestAt.AddSeconds(-1) &&
                (string.IsNullOrWhiteSpace(status.Vendor) || status.Vendor.Equals(vendor, StringComparison.OrdinalIgnoreCase)))
            {
                if (status.State.Equals("success", StringComparison.OrdinalIgnoreCase)) return;
                if (status.State.Equals("error", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(status.Message);
            }
            await Task.Delay(500, token);
        }
        throw new TimeoutException("Driver Broker در زمان تعیین‌شده پاسخ نداد.");
    }

    private static BrokerStatus? ReadStatus()
    {
        try
        {
            if (!File.Exists(DriverBrokerService.StatusPath)) return null;
            return JsonSerializer.Deserialize<BrokerStatus>(File.ReadAllText(DriverBrokerService.StatusPath));
        }
        catch { return null; }
    }

    private static async Task<(int ExitCode, string Output)> ScAsync(IEnumerable<string> args, CancellationToken token)
    {
        string sc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "sc.exe");
        var psi = new ProcessStartInfo
        {
            FileName = sc,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("sc.exe اجرا نشد.");
        string output = await p.StandardOutput.ReadToEndAsync(token);
        string error = await p.StandardError.ReadToEndAsync(token);
        await p.WaitForExitAsync(token);
        return (p.ExitCode, (output + "\n" + error).Trim());
    }
}
