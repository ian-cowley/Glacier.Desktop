namespace Glacier.Desktop.Automation.Windows;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// Pure .NET 10 Native AOT Windows input driver backed by zero-reflection <c>user32.dll</c>
/// (<c>GetCursorPos</c> and <c>SendInput</c>).
/// Strictly enforces <see cref="DryRun"/> = <c>true</c> and <see cref="AllowLiveOsInjection"/> = <c>false</c> by default.
/// </summary>
public sealed unsafe partial class Win32InputDriver : IOsInputDriver
{
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x1000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT_UNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUT_UNION u;
    }

    private readonly OsInputDriverOptions _options;
    private bool _disposed;

    public string BackendName => OperatingSystem.IsWindows() ? "Win32-SendInput" : "Win32-Unavailable";
    public bool DryRun => _options.DryRun;
    public bool AllowLiveOsInjection => _options.AllowLiveOsInjection;

    public Win32InputDriver(OsInputDriverOptions? options = null)
    {
        _options = options ?? new OsInputDriverOptions();
    }

    public OsCursorPoint GetCursorPosition()
    {
        if (!OperatingSystem.IsWindows() || _disposed)
            return default;

        POINT pt;
        return GetCursorPos(&pt) != 0 ? new OsCursorPoint(pt.X, pt.Y) : default;
    }

    public bool SendMouseMove(float x, float y)
    {
        if (!CanInject()) return false;
        var (nx, ny) = NormalizeVirtualDesktop(x, y);
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            u = new INPUT_UNION
            {
                mi = new MOUSEINPUT
                {
                    dx = nx,
                    dy = ny,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                }
            }
        };
        return SendInput(1, &input, Unsafe.SizeOf<INPUT>()) == 1;
    }

    public bool SendMouseClick(float x, float y, OsMouseButton button = OsMouseButton.Left, int clicks = 1)
    {
        if (!CanInject()) return false;
        var (nx, ny) = NormalizeVirtualDesktop(x, y);
        (uint downFlag, uint upFlag) = button switch
        {
            OsMouseButton.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
            OsMouseButton.Middle => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
            _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
        };

        int count = Math.Clamp(clicks, 1, 3);
        uint baseFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
        uint sent = 0;
        var inputs = stackalloc INPUT[2];

        for (int i = 0; i < count; i++)
        {
            inputs[0] = new INPUT { type = INPUT_MOUSE, u = new INPUT_UNION { mi = new MOUSEINPUT { dx = nx, dy = ny, dwFlags = baseFlags | downFlag } } };
            inputs[1] = new INPUT { type = INPUT_MOUSE, u = new INPUT_UNION { mi = new MOUSEINPUT { dx = nx, dy = ny, dwFlags = baseFlags | upFlag } } };
            sent += SendInput(2, inputs, Unsafe.SizeOf<INPUT>());
        }
        return sent == (uint)(count * 2);
    }

    public bool SendScroll(float deltaX, float deltaY)
    {
        if (!CanInject()) return false;
        bool ok = true;
        if (MathF.Abs(deltaY) > 0.01f)
        {
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                u = new INPUT_UNION { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_WHEEL, mouseData = unchecked((uint)(int)MathF.Round(deltaY)) } }
            };
            ok &= SendInput(1, &input, Unsafe.SizeOf<INPUT>()) == 1;
        }
        if (MathF.Abs(deltaX) > 0.01f)
        {
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                u = new INPUT_UNION { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_HWHEEL, mouseData = unchecked((uint)(int)MathF.Round(deltaX)) } }
            };
            ok &= SendInput(1, &input, Unsafe.SizeOf<INPUT>()) == 1;
        }
        return ok;
    }

    public bool SendKey(ushort virtualKey, bool isDown, bool isExtended = false)
    {
        if (!CanInject()) return false;
        uint flags = (isDown ? 0u : KEYEVENTF_KEYUP) | (isExtended ? KEYEVENTF_EXTENDEDKEY : 0u);
        var input = new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new INPUT_UNION { ki = new KEYBDINPUT { wVk = virtualKey, dwFlags = flags } }
        };
        return SendInput(1, &input, Unsafe.SizeOf<INPUT>()) == 1;
    }

    public bool SendUnicodeText(string text)
    {
        if (!CanInject() || string.IsNullOrEmpty(text)) return false;
        uint sent = 0;
        var inputs = stackalloc INPUT[2];
        for (int i = 0; i < text.Length; i++)
        {
            inputs[0] = new INPUT { type = INPUT_KEYBOARD, u = new INPUT_UNION { ki = new KEYBDINPUT { wScan = text[i], dwFlags = KEYEVENTF_UNICODE } } };
            inputs[1] = new INPUT { type = INPUT_KEYBOARD, u = new INPUT_UNION { ki = new KEYBDINPUT { wScan = text[i], dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } };
            sent += SendInput(2, inputs, Unsafe.SizeOf<INPUT>());
        }
        return sent == (uint)(text.Length * 2);
    }

    private static (int Nx, int Ny) NormalizeVirtualDesktop(float x, float y)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN) - 1);
        int vh = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN) - 1);
        int nx = (int)Math.Clamp(Math.Round(((x - vx) / vw) * 65535.0), 0, 65535);
        int ny = (int)Math.Clamp(Math.Round(((y - vy) / vh) * 65535.0), 0, 65535);
        return (nx, ny);
    }

    private bool CanInject() => !_disposed && OperatingSystem.IsWindows() && _options.IsLiveInjectionAllowed;

    public void Dispose() => _disposed = true;

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(POINT* lpPoint);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint cInputs, INPUT* pInputs, int cbSize);
}
