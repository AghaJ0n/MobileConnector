using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Text;

namespace MRR.MobileConnector.Services;

internal static class DiagnosticsService
{
    public static async Task<string> RunAsync(ToolRuntime runtime, CancellationToken cancellationToken)
    {
        var report = new StringBuilder();
        void Line(string value = "") => report.AppendLine(value);

        Line("Mobile Connector diagnostics");
        Line("Generated: " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
        Line("App version: " + Application.ProductVersion);
        Line("OS: " + RuntimeInformation.OSDescription);
        Line("Process architecture: " + RuntimeInformation.ProcessArchitecture);
        Line("Runtime folder: " + runtime.DirectoryPath);
        Line("Runtime files: " + (ToolRuntime.HasTools(runtime.DirectoryPath) ? "OK" : "INCOMPLETE"));
        Line();

        await AppendCommand(report, "ADB version", runtime.Adb, new[] { "version" }, cancellationToken);
        await AppendCommand(report, "ADB devices", runtime.Adb, new[] { "devices", "-l" }, cancellationToken);
        await AppendCommand(report, "ADB server status", runtime.Adb, new[] { "server-status" }, cancellationToken, optional: true);
        await AppendCommand(report, "ADB mDNS services", runtime.Adb, new[] { "mdns", "services" }, cancellationToken, optional: true);
        await AppendCommand(report, "scrcpy version", runtime.Scrcpy, new[] { "--version" }, cancellationToken);

        return report.ToString().TrimEnd();
    }

    private static async Task AppendCommand(StringBuilder report, string title, string executable,
        IReadOnlyList<string> args, CancellationToken cancellationToken, bool optional = false)
    {
        report.AppendLine("=== " + title + " ===");
        try
        {
            var result = await CommandRunner.RunAsync(executable, args, TimeSpan.FromSeconds(12), cancellationToken: cancellationToken);
            report.AppendLine("Exit code: " + result.ExitCode);
            report.AppendLine(string.IsNullOrWhiteSpace(result.Output) ? "(no output)" : result.Output.Trim());
            if (optional && !result.Ok) report.AppendLine("Note: this optional command is not supported by every ADB build.");
        }
        catch (Exception ex)
        {
            report.AppendLine("ERROR: " + ex.Message);
        }
        report.AppendLine();
    }
}
