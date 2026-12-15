namespace Glacier.Desktop.Windowing;

using System;
using System.Runtime.InteropServices;
using Glacier.Desktop.Windowing.Platform.Win32;

/// <summary>
/// Cross-platform OS clipboard abstraction.
/// </summary>
public interface IClipboard
{
    string? GetText();
    void SetText(string text);
}

/// <summary>
/// Thread-safe in-memory clipboard fallback for headless tests and platforms without active display servers.
/// </summary>
public sealed class InMemoryClipboard : IClipboard
{
    private string? _text;
    public string? GetText() => _text;
    public void SetText(string text) => _text = text ?? string.Empty;
}

/// <summary>
/// Native Win32 UTF-16 clipboard backed by <c>OpenClipboard</c> / <c>CF_UNICODETEXT</c>.
/// </summary>
public sealed unsafe class Win32Clipboard : IClipboard
{
    private readonly IntPtr _hwnd;

    public Win32Clipboard(IntPtr hwnd = default)
    {
        _hwnd = hwnd;
    }

    public string? GetText()
    {
        if (!OperatingSystem.IsWindows() || !User32.OpenClipboard(_hwnd))
        {
            return null;
        }
        try
        {
            IntPtr handle = User32.GetClipboardData(User32.CF_UNICODETEXT);
            if (handle == IntPtr.Zero) return null;

            IntPtr ptr = Kernel32.GlobalLock(handle);
            if (ptr == IntPtr.Zero) return null;
            try
            {
                return Marshal.PtrToStringUni(ptr);
            }
            finally
            {
                Kernel32.GlobalUnlock(handle);
            }
        }
        finally
        {
            User32.CloseClipboard();
        }
    }

    public void SetText(string text)
    {
        text ??= string.Empty;
        if (!OperatingSystem.IsWindows() || !User32.OpenClipboard(_hwnd))
        {
            return;
        }
        try
        {
            User32.EmptyClipboard();
            nuint bytes = (nuint)(text.Length + 1) * sizeof(char);
            IntPtr hMem = Kernel32.GlobalAlloc(User32.GMEM_MOVEABLE, bytes);
            if (hMem == IntPtr.Zero) return;

            IntPtr dst = Kernel32.GlobalLock(hMem);
            if (dst == IntPtr.Zero)
            {
                Kernel32.GlobalFree(hMem);
                return;
            }
            try
            {
                var dstSpan = new Span<char>((void*)dst, text.Length + 1);
                text.AsSpan().CopyTo(dstSpan);
                dstSpan[text.Length] = '\0';
            }
            finally
            {
                Kernel32.GlobalUnlock(hMem);
            }

            if (User32.SetClipboardData(User32.CF_UNICODETEXT, hMem) == IntPtr.Zero)
            {
                Kernel32.GlobalFree(hMem);
            }
        }
        finally
        {
            User32.CloseClipboard();
        }
    }
}

public static class ClipboardFactory
{
    public static IClipboard Create(IWindow? window = null)
    {
        if (OperatingSystem.IsWindows() && window is Win32Window)
        {
            return new Win32Clipboard(window.NativeHandle);
        }
        return new InMemoryClipboard();
    }
}
