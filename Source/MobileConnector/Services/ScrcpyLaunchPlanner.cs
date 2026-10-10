using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MRR.MobileConnector;

namespace MRR.MobileConnector.Services;

internal sealed record ScrcpyLaunchPlan(
    int MaxSize,
    int VideoBitRateMbps,
    int MaxFps,
    string RenderFit,
    string? Crop);

internal static class ScrcpyLaunchPlanner
{
    private sealed record DeviceDisplay(int Width, int Height);
    private sealed record HostProfile(int LogicalProcessors, ulong TotalMemoryBytes, int MonitorWidth, int MonitorHeight);

    public static async Task<ScrcpyLaunchPlan> BuildAsync(
        ToolRuntime runtime,
        string serial,
        ScrcpyPreferences preferences,
        CancellationToken cancellationToken)
    {
        preferences.Normalize();

        DeviceDisplay? display = await TryGetDeviceDisplayAsync(runtime, serial, cancellationToken);
        bool wireless = await IsWirelessAsync(runtime, serial, cancellationToken);
        HostProfile host = GetHostProfile();

        int maxSize = preferences.MaxSize;
        int bitRate = preferences.VideoBitRateMbps;
        int maxFps = preferences.MaxFps;

        if (preferences.QualityMode == "Auto")
        {
            double? adbLatencyMs = wireless
                ? await TryMeasureAdbLatencyAsync(runtime, serial, cancellationToken)
                : null;

            (maxSize, bitRate, maxFps) = ChooseAutoQuality(host, display, wireless, adbLatencyMs);
        }

        string renderFit = preferences.DisplayFit == "Stretch" ? "stretched" : "letterbox";
        string? crop = null;
        if (preferences.DisplayFit == "Fill" && display is not null)
            crop = ComputeCenteredFillCrop(display.Width, display.Height, host.MonitorWidth, host.MonitorHeight);

        return new ScrcpyLaunchPlan(maxSize, bitRate, maxFps, renderFit, crop);
    }

    private static (int MaxSize, int BitRate, int Fps) ChooseAutoQuality(
        HostProfile host,
        DeviceDisplay? display,
        bool wireless,
        double? adbLatencyMs)
    {
        double memoryGb = host.TotalMemoryBytes / 1024d / 1024d / 1024d;
        bool weakHost = host.LogicalProcessors <= 4 || memoryGb < 6;
        bool modestHost = host.LogicalProcessors <= 6 || memoryGb < 8;
        bool strongHost = host.LogicalProcessors >= 10 && memoryGb >= 12;

        // Auto deliberately favors stable frame pacing and low latency over maximum image quality.
        if (weakHost)
            return (1280, wireless ? 4 : 5, 30);

        if (wireless)
        {
            if (adbLatencyMs is >= 120)
                return (1280, 4, 30);

            if (adbLatencyMs is >= 70 || modestHost)
                return (1600, 6, 60);

            return (1920, 8, 60);
        }

        int monitorShort = Math.Min(host.MonitorWidth, host.MonitorHeight);
        int target = strongHost && monitorShort >= 1400 ? 2160 : modestHost ? 1600 : 1920;

        if (display is not null)
        {
            int deviceLong = Math.Max(display.Width, display.Height);
            if (deviceLong <= 1280) target = 1280;
            else if (deviceLong <= 1600) target = Math.Min(target, 1600);
            else if (deviceLong <= 1920) target = Math.Min(target, 1920);
        }

        int bitrate = target >= 2160 ? 12 : target >= 1920 ? 10 : target >= 1600 ? 8 : 5;
        return (target, bitrate, 60);
    }

    private static async Task<DeviceDisplay?> TryGetDeviceDisplayAsync(
        ToolRuntime runtime,
        string serial,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await AdbClient.CommandAsync(
                runtime, cancellationToken, "-s", serial, "shell", "wm", "size");
            if (!result.Ok) return null;

            Match match = Regex.Match(result.Output, @"Override size:\s*(\d+)\s*x\s*(\d+)", RegexOptions.IgnoreCase);
            if (!match.Success)
                match = Regex.Match(result.Output, @"Physical size:\s*(\d+)\s*x\s*(\d+)", RegexOptions.IgnoreCase);
            if (!match.Success)
                match = Regex.Match(result.Output, @"\b(\d{3,5})\s*x\s*(\d{3,5})\b");

            if (!match.Success ||
                !int.TryParse(match.Groups[1].Value, out int width) ||
                !int.TryParse(match.Groups[2].Value, out int height) ||
                width < 320 || height < 320)
                return null;

            return new DeviceDisplay(width, height);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool> IsWirelessAsync(
        ToolRuntime runtime,
        string serial,
        CancellationToken cancellationToken)
    {
        if (serial.Contains("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(serial, @"^(?:\[[0-9a-fA-F:%\.]+\]|(?:\d{1,3}\.){3}\d{1,3}|[A-Za-z0-9.-]+):\d+$"))
            return true;

        try
        {
            var devices = await AdbClient.DevicesAsync(runtime, cancellationToken);
            var device = devices.FirstOrDefault(d => d.Serial.Equals(serial, StringComparison.OrdinalIgnoreCase));
            return device is not null && device.Link.Equals("Wi-Fi", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<double?> TryMeasureAdbLatencyAsync(
        ToolRuntime runtime,
        string serial,
        CancellationToken cancellationToken)
    {
        try
        {
            var samples = new List<double>(3);
            for (int i = 0; i < 3; i++)
            {
                var sw = Stopwatch.StartNew();
                var result = await AdbClient.CommandAsync(
                    runtime, cancellationToken, "-s", serial, "shell", "echo", "mc-probe");
                sw.Stop();
                if (result.Ok) samples.Add(sw.Elapsed.TotalMilliseconds);
            }

            return samples.Count == 0 ? null : samples.Average();
        }
        catch
        {
            return null;
        }
    }

    internal static string? ComputeCenteredFillCrop(
        int deviceWidth,
        int deviceHeight,
        int monitorWidth,
        int monitorHeight)
    {
        if (deviceWidth <= 0 || deviceHeight <= 0 || monitorWidth <= 0 || monitorHeight <= 0)
            return null;

        double monitorAspect = (double)Math.Max(monitorWidth, monitorHeight) /
                               Math.Min(monitorWidth, monitorHeight);
        bool naturalPortrait = deviceHeight >= deviceWidth;
        double desiredAspect = naturalPortrait ? 1d / monitorAspect : monitorAspect;
        double sourceAspect = (double)deviceWidth / deviceHeight;

        if (Math.Abs(sourceAspect - desiredAspect) / desiredAspect < 0.01)
            return null;

        int cropWidth = deviceWidth;
        int cropHeight = deviceHeight;
        if (sourceAspect > desiredAspect)
            cropWidth = AlignDown((int)Math.Floor(deviceHeight * desiredAspect), 8);
        else
            cropHeight = AlignDown((int)Math.Floor(deviceWidth / desiredAspect), 8);

        cropWidth = Math.Clamp(cropWidth, 8, deviceWidth);
        cropHeight = Math.Clamp(cropHeight, 8, deviceHeight);
        int x = AlignDown(Math.Max(0, (deviceWidth - cropWidth) / 2), 2);
        int y = AlignDown(Math.Max(0, (deviceHeight - cropHeight) / 2), 2);

        if (x + cropWidth > deviceWidth) x = Math.Max(0, deviceWidth - cropWidth);
        if (y + cropHeight > deviceHeight) y = Math.Max(0, deviceHeight - cropHeight);

        return $"{cropWidth}:{cropHeight}:{x}:{y}";
    }

    private static int AlignDown(int value, int alignment) =>
        value <= 0 ? 0 : value - (value % alignment);

    private static HostProfile GetHostProfile()
    {
        int width = Screen.PrimaryScreen?.Bounds.Width ?? 1920;
        int height = Screen.PrimaryScreen?.Bounds.Height ?? 1080;
        ulong memory = TryGetPhysicalMemoryBytes();
        if (memory == 0) memory = 8UL * 1024 * 1024 * 1024;
        return new HostProfile(Environment.ProcessorCount, memory, width, height);
    }

    private static ulong TryGetPhysicalMemoryBytes()
    {
        try
        {
            var status = new MemoryStatusEx
            {
                dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>()
            };
            return GlobalMemoryStatusEx(ref status) ? status.ullTotalPhys : 0;
        }
        catch
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}
