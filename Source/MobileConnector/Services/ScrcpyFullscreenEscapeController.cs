using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MRR.MobileConnector.Services;

/// <summary>
/// Makes Escape leave scrcpy fullscreen on Windows without changing Escape
/// behaviour while the scrcpy window is not fullscreen.
/// </summary>
internal sealed class ScrcpyFullscreenEscapeController : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int VkEscape = 0x1B;
    private const int VkF11 = 0x7A;
    private const uint MonitorDefaultToNearest = 0x00000002;

    private readonly object _gate = new();
    private readonly HashSet<uint> _scrcpyProcessIds = new();
    private readonly LowLevelKeyboardProc? _callback;
    private IntPtr _hook;
    private bool _suppressEscapeUntilKeyUp;
    private bool _disposed;

    public ScrcpyFullscreenEscapeController()
    {
        if (!OperatingSystem.IsWindows()) return;

        _callback = HookCallback;
        IntPtr module = IntPtr.Zero;
        try
        {
            using var current = Process.GetCurrentProcess();
            string? moduleName = current.MainModule?.ModuleName;
            if (!string.IsNullOrWhiteSpace(moduleName))
                module = GetModuleHandleW(moduleName);
        }
        catch
        {
            // WH_KEYBOARD_LL also works with a null module handle on supported
            // Windows versions for a callback in the current process.
        }

        _hook = SetWindowsHookExW(WhKeyboardLl, _callback, module, 0);
    }

    public bool IsAvailable => _hook != IntPtr.Zero;

    public void Track(int processId)
    {
        if (processId <= 0) return;
        lock (_gate) _scrcpyProcessIds.Add((uint)processId);
    }

    public void Untrack(int processId)
    {
        if (processId <= 0) return;
        lock (_gate) _scrcpyProcessIds.Remove((uint)processId);
    }

    private bool IsTracked(uint processId)
    {
        lock (_gate) return _scrcpyProcessIds.Contains(processId);
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int message = unchecked((int)wParam.ToInt64());
            bool down = message is WmKeyDown or WmSysKeyDown;
            bool up = message is WmKeyUp or WmSysKeyUp;

            if ((down || up) && Marshal.ReadInt32(lParam) == VkEscape)
            {
                if (_suppressEscapeUntilKeyUp)
                {
                    if (up) _suppressEscapeUntilKeyUp = false;
                    return (IntPtr)1;
                }

                if (down)
                {
                    IntPtr foreground = GetForegroundWindow();
                    if (foreground != IntPtr.Zero)
                    {
                        _ = GetWindowThreadProcessId(foreground, out uint processId);
                        if (processId != 0 && IsTracked(processId) && IsFullscreen(foreground))
                        {
                            // scrcpy natively toggles fullscreen with F11. Post the
                            // native shortcut to its focused window and swallow Esc,
                            // so Esc does not also get forwarded to Android as BACK.
                            PostMessageW(foreground, WmKeyDown, (IntPtr)VkF11, (IntPtr)0x00570001);
                            PostMessageW(foreground, WmKeyUp, (IntPtr)VkF11,
                                new IntPtr(unchecked((int)0xC0570001)));
                            _suppressEscapeUntilKeyUp = true;
                            return (IntPtr)1;
                        }
                    }
                }
            }
        }

        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private static bool IsFullscreen(IntPtr window)
    {
        if (!GetWindowRect(window, out Rect rect)) return false;
        IntPtr monitor = MonitorFromWindow(window, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return false;

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(monitor, ref info)) return false;

        const int tolerance = 2;
        return Math.Abs(rect.Left - info.Monitor.Left) <= tolerance &&
               Math.Abs(rect.Top - info.Monitor.Top) <= tolerance &&
               Math.Abs(rect.Right - info.Monitor.Right) <= tolerance &&
               Math.Abs(rect.Bottom - info.Monitor.Bottom) <= tolerance;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
        lock (_gate) _scrcpyProcessIds.Clear();
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);
}
