using System.Diagnostics;

namespace MRR.MobileConnector.Services;

internal sealed record CommandResult(int ExitCode, string Output)
{
    public bool Ok => ExitCode == 0;
}

internal sealed record ProcessExitInfo(int ExitCode, string Output);

internal static class CommandRunner
{
    public static async Task<CommandResult> RunAsync(string executable, IEnumerable<string> args,
        TimeSpan? timeout = null, string? stdin = null, CancellationToken cancellationToken = default)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin != null,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = info };
        if (!process.Start())
            throw new InvalidOperationException("Failed to start " + Path.GetFileName(executable));

        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();

        if (stdin != null)
        {
            try
            {
                await process.StandardInput.WriteLineAsync(stdin);
                await process.StandardInput.FlushAsync();
            }
            catch (IOException)
            {
                // The child may exit before reading stdin. Its exit code/output below is more useful.
            }
            finally
            {
                process.StandardInput.Close();
            }
        }

        using var timeoutCts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(25));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, cancellationToken);
        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            string partial = await CollectAfterKillAsync(process, stdout, stderr);
            return new CommandResult(124, string.IsNullOrWhiteSpace(partial)
                ? "مهلت اجرای فرمان تمام شد (Timeout)."
                : "مهلت اجرای فرمان تمام شد (Timeout).\n" + partial);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            await CollectAfterKillAsync(process, stdout, stderr);
            throw;
        }

        string output = ((await stdout) + "\n" + (await stderr)).Trim();
        return new CommandResult(process.ExitCode, output);
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch { }
    }

    private static async Task<string> CollectAfterKillAsync(Process process, Task<string> stdout, Task<string> stderr)
    {
        try
        {
            using var killWait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(killWait.Token);
        }
        catch { }

        string a = stdout.IsCompletedSuccessfully ? stdout.Result : string.Empty;
        string b = stderr.IsCompletedSuccessfully ? stderr.Result : string.Empty;
        return (a + "\n" + b).Trim();
    }

    /// <summary>
    /// Starts a long-running GUI/console process and waits briefly for an immediate startup failure.
    /// Output is continuously drained so a long scrcpy session cannot block on full pipes.
    /// </summary>
    public static async Task LaunchCheckedAsync(string filename, IEnumerable<string> args,
        string? workingDirectory = null, string? adbPath = null,
        TimeSpan? startupGrace = null, CancellationToken cancellationToken = default,
        Func<ProcessExitInfo, Task>? unexpectedExit = null,
        Action<int>? processStarted = null, Action<int>? processExited = null)
    {
        var info = new ProcessStartInfo(filename)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(filename) ?? AppContext.BaseDirectory
        };
        foreach (var item in args) info.ArgumentList.Add(item);
        if (adbPath != null) info.Environment["ADB"] = adbPath;

        var process = new Process { StartInfo = info, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Unable to start " + Path.GetFileName(filename));

            int processId = process.Id;
            processStarted?.Invoke(processId);
            bool exitNotified = false;
            void NotifyExit()
            {
                if (exitNotified) return;
                exitNotified = true;
                try { processExited?.Invoke(processId); } catch { }
            }

            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            Task wait = process.WaitForExitAsync();
            Task delay = Task.Delay(startupGrace ?? TimeSpan.FromMilliseconds(1400), cancellationToken);
            Task first = await Task.WhenAny(wait, delay);

            cancellationToken.ThrowIfCancellationRequested();
            if (first == wait)
            {
                await wait;
                string output = ((await stdout) + "\n" + (await stderr)).Trim();
                int exitCode = process.ExitCode;
                NotifyExit();
                process.Dispose();
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(output)
                    ? $"scrcpy بلافاصله با کد {exitCode} بسته شد. Runtime و اتصال گوشی را بررسی کنید."
                    : "scrcpy اجرا نشد:\n\n" + output);
            }

            // Ownership is intentionally transferred to this background cleanup task.
            // The stdout/stderr readers keep draining the pipes for the whole session.
            _ = Task.Run(async () =>
            {
                try
                {
                    await wait;
                    string output = ((await stdout) + "\n" + (await stderr)).Trim();
                    int exitCode = process.ExitCode;
                    if (unexpectedExit is not null && IsUnexpectedScrcpyExit(exitCode, output))
                    {
                        string tail = output.Length <= 8000 ? output : output[^8000..];
                        await unexpectedExit(new ProcessExitInfo(exitCode, tail));
                    }
                }
                catch { }
                finally
                {
                    NotifyExit();
                    process.Dispose();
                }
            });
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    private static bool IsUnexpectedScrcpyExit(int exitCode, string output)
    {
        if (exitCode != 0) return true;
        if (string.IsNullOrWhiteSpace(output)) return false;
        string[] markers =
        {
            "device disconnected", "device offline", "connection closed",
            "could not find", "adb: error", "ERROR: Device", "ERROR: Could not"
        };
        return markers.Any(marker => output.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    public static void OpenShell(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}
