using MRR.MobileConnector;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace MRR.MobileConnector.Services;

internal sealed record AndroidDevice(string Serial, string State, string Model, string Link);
internal sealed record AdbMdnsService(string ServiceType, string Endpoint, string Ip, int Port);

internal static class AdbClient
{
    public static async Task<CommandResult> CommandAsync(ToolRuntime runtime, CancellationToken cancellationToken = default, params string[] args) =>
        await CommandRunner.RunAsync(runtime.Adb, args, cancellationToken: cancellationToken);

    public static async Task<IReadOnlyList<AndroidDevice>> DevicesAsync(ToolRuntime runtime, CancellationToken cancellationToken = default)
    {
        var result = await CommandAsync(runtime, cancellationToken, "devices", "-l");
        if (!result.Ok) throw new InvalidOperationException(result.Output);

        var devices = new List<AndroidDevice>();
        foreach (string rawLine in result.Output.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices attached", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith('*') || line.StartsWith("adb server", StringComparison.OrdinalIgnoreCase))
                continue;

            var m = Regex.Match(line, @"^(\S+)\s+(.+)$");
            if (!m.Success) continue;

            string serial = m.Groups[1].Value;
            string rest = m.Groups[2].Value.Trim();
            string state;
            string details;

            if (rest.StartsWith("no permissions", StringComparison.OrdinalIgnoreCase))
            {
                state = "no permissions";
                details = rest["no permissions".Length..].Trim();
            }
            else
            {
                int split = rest.IndexOfAny(new[] { ' ', '\t' });
                state = split < 0 ? rest : rest[..split];
                details = split < 0 ? string.Empty : rest[(split + 1)..].Trim();
            }

            string model = Regex.Match(details, @"\bmodel:(\S+)", RegexOptions.IgnoreCase).Groups[1].Value;
            string link = LooksEmulator(serial) ? "Emulator" : LooksWireless(serial) ? "Wi-Fi" : "USB";
            devices.Add(new(serial, state.ToLowerInvariant(), string.IsNullOrWhiteSpace(model) ? "—" : model, link));
        }

        return devices;
    }

    public static async Task<IReadOnlyList<AdbMdnsService>> MdnsServicesAsync(ToolRuntime runtime, CancellationToken cancellationToken = default)
    {
        var result = await CommandAsync(runtime, cancellationToken, "mdns", "services");
        if (!result.Ok) return Array.Empty<AdbMdnsService>();

        var services = new List<AdbMdnsService>();
        foreach (string rawLine in result.Output.Split('\n'))
        {
            string line = rawLine.Trim();
            string? type = line.Contains("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase) ? "connect" :
                line.Contains("_adb-tls-pairing._tcp", StringComparison.OrdinalIgnoreCase) ? "pairing" : null;
            if (type is null || !TryFindIpEndpoint(line, out string address, out int port, out string endpoint)) continue;
            services.Add(new(type, endpoint, address, port));
        }

        return services
            .GroupBy(s => s.ServiceType + "|" + s.Endpoint, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static bool TryFindIpEndpoint(string line, out string address, out int port, out string endpoint)
    {
        address = string.Empty;
        port = 0;
        endpoint = string.Empty;

        // Bracketed IPv6 is unambiguous and is the canonical ADB endpoint form.
        foreach (Match match in Regex.Matches(line, @"\[(?<ip>[0-9a-fA-F:%\.]+)\]:(?<port>\d{1,5})"))
        {
            if (TryCreateEndpoint(match.Groups["ip"].Value, match.Groups["port"].Value, out address, out port, out endpoint))
                return true;
        }

        // ADB currently prints IPv4 endpoints in this form for mDNS services.
        foreach (Match match in Regex.Matches(line, @"(?<![0-9A-Fa-f:])(?<ip>\d{1,3}(?:\.\d{1,3}){3}):(?<port>\d{1,5})(?!\d)"))
        {
            if (TryCreateEndpoint(match.Groups["ip"].Value, match.Groups["port"].Value, out address, out port, out endpoint))
                return true;
        }

        return false;
    }

    private static bool TryCreateEndpoint(string ipText, string portText, out string address, out int port, out string endpoint)
    {
        address = string.Empty;
        endpoint = string.Empty;
        port = 0;
        string normalizedIp = ipText;
        if (!IPAddress.TryParse(normalizedIp, out var ip) ||
            !int.TryParse(portText, out port) || port < 1 || port > 65535)
            return false;

        address = ip.ToString();
        endpoint = FormatEndpoint(ip, port);
        return true;
    }

    private static bool LooksEmulator(string serial) =>
        Regex.IsMatch(serial, @"^emulator-\d+$", RegexOptions.IgnoreCase) ||
        Regex.IsMatch(serial, @"^127\.0\.0\.1:\d+$", RegexOptions.IgnoreCase);

    private static bool LooksWireless(string serial) =>
        serial.Contains("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase) ||
        Regex.IsMatch(serial, @"^(?:\[[0-9a-fA-F:%\.]+\]|\d{1,3}(?:\.\d{1,3}){3}|[A-Za-z0-9.-]+):\d+$");

    public static string Endpoint(string ip, string port)
    {
        string rawIp = ip.Trim();
        if (rawIp.StartsWith('[') && rawIp.EndsWith(']')) rawIp = rawIp[1..^1];
        if (!IPAddress.TryParse(rawIp, out var address) ||
            !int.TryParse(port.Trim(), out int p) || p < 1 || p > 65535)
            throw new ArgumentException("IP یا پورت معتبر نیست. نمونه: 192.168.1.42 و 37123");
        return FormatEndpoint(address, p);
    }

    private static string FormatEndpoint(IPAddress address, int port) =>
        address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]:{port}" : $"{address}:{port}";

    public static bool TryGetEndpointAddress(string endpoint, out string address)
    {
        address = string.Empty;
        if (string.IsNullOrWhiteSpace(endpoint)) return false;
        string value = endpoint.Trim();

        if (value.StartsWith('['))
        {
            int close = value.IndexOf(']');
            if (close <= 1) return false;
            string ipText = value[1..close];
            if (!IPAddress.TryParse(ipText, out var ipv6)) return false;
            address = ipv6.ToString();
            return true;
        }

        int colon = value.LastIndexOf(':');
        if (colon <= 0) return false;
        string host = value[..colon];
        if (!IPAddress.TryParse(host, out var ip)) return false;
        address = ip.ToString();
        return true;
    }

    public static async Task<CommandResult> PairAsync(ToolRuntime runtime, string endpoint, string code, CancellationToken cancellationToken = default)
    {
        if (!Regex.IsMatch(code, @"^\d{6}$"))
            throw new ArgumentException("کد جفت‌سازی باید ۶ رقم باشد.");

        // Send the secret through stdin, not process arguments/logs.
        return await CommandRunner.RunAsync(runtime.Adb, new[] { "pair", endpoint }, TimeSpan.FromSeconds(40), code, cancellationToken);
    }

    public static async Task<CommandResult> ConnectAsync(ToolRuntime runtime, string endpoint, CancellationToken cancellationToken = default) =>
        await CommandRunner.RunAsync(runtime.Adb, new[] { "connect", endpoint }, TimeSpan.FromSeconds(30), cancellationToken: cancellationToken);

    public static async Task MirrorAsync(ToolRuntime runtime, string serial, ScrcpyPreferences preferences,
        CancellationToken cancellationToken = default, Func<ProcessExitInfo, Task>? unexpectedExit = null,
        Action<int>? processStarted = null, Action<int>? processExited = null)
    {
        preferences.Normalize();
        ScrcpyLaunchPlan plan = await ScrcpyLaunchPlanner.BuildAsync(runtime, serial, preferences, cancellationToken);

        var args = new List<string> { "-s", serial };
        if (!string.IsNullOrWhiteSpace(plan.Crop)) args.Add("--crop=" + plan.Crop);
        if (plan.MaxSize > 0) args.Add("--max-size=" + plan.MaxSize);
        args.Add("--video-bit-rate=" + plan.VideoBitRateMbps + "M");
        args.Add("--max-fps=" + plan.MaxFps);
        args.Add("--render-fit=" + plan.RenderFit);
        if (preferences.Fullscreen) args.Add("--fullscreen");
        if (preferences.TurnScreenOff) args.Add("--turn-screen-off");
        if (preferences.StayAwake) args.Add("--stay-awake");
        if (preferences.NoAudio) args.Add("--no-audio");

        switch (preferences.ControlProfile)
        {
            case "Normal":
                args.Add("--keyboard=sdk");
                args.Add("--mouse=sdk");
                break;
            case "Desktop":
                args.Add("--keyboard=uhid");
                args.Add("--mouse=uhid");
                break;
            default:
                args.Add("--keyboard=uhid");
                args.Add("--mouse=sdk");
                break;
        }
        args.Add("--shortcut-mod=" + preferences.ShortcutModifier);

        await CommandRunner.LaunchCheckedAsync(runtime.Scrcpy, args, runtime.DirectoryPath, runtime.Adb,
            TimeSpan.FromMilliseconds(1400), cancellationToken, unexpectedExit, processStarted, processExited);
    }
}
