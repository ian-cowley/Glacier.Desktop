namespace Glacier.Desktop.UI.Controls;

using System;
using System.Runtime.InteropServices;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

/// <summary>
/// Modal dialog overlay blocking background pointer input and supporting Escape dismissal.
/// </summary>
public sealed class DialogOverlay : VisualNode
{
    private readonly VectorPath _path = new(24);
    private readonly DesktopButton _okButton;
    private readonly DesktopButton? _cancelButton;
    private VisualNode? _body;

    public string Title { get; set; }
    public float DialogWidth { get; set; } = 420f;
    public float DialogHeight { get; set; } = 220f;
    public bool CloseOnEscape { get; set; } = true;
    public bool? DialogResult { get; private set; }
    public PopupOverlayHost? OverlayHost { get; set; }
    public Action<bool?>? Closed;

    public VisualNode? Body
    {
        get => _body;
        set { if (_body != null) _body.Parent = null; _body = value; if (_body != null) _body.Parent = this; }
    }

    public DialogOverlay(string title, VisualNode? body = null, bool showCancel = true)
    {
        Title = title ?? "Dialog";
        Body = body;
        Focusable = true;

        _okButton = new DesktopButton("OK", () => CloseWithResult(true)) { Width = 88f, Height = 30f };
        _okButton.Parent = this;
        if (showCancel)
        {
            _cancelButton = new DesktopButton("Cancel", () => CloseWithResult(false)) { Width = 88f, Height = 30f };
            _cancelButton.Parent = this;
        }
    }

    public void CloseWithResult(bool? result)
    {
        DialogResult = result;
        OverlayHost?.Close(this);
        Closed?.Invoke(result);
    }

    public override int GetVisualChildCount() => (_body != null ? 1 : 0) + 1 + (_cancelButton != null ? 1 : 0);
    public override VisualNode GetVisualChild(int index)
    {
        int idx = index;
        if (_body != null) { if (idx == 0) return _body; idx--; }
        if (idx == 0) return _okButton;
        if (idx == 1 && _cancelButton != null) return _cancelButton;
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    public override void Arrange(in LayoutBox finalBounds)
    {
        Bounds = finalBounds;
        float dw = MathF.Min(DialogWidth, MathF.Max(200f, finalBounds.DesiredWidth - 40f));
        float dh = MathF.Min(DialogHeight, MathF.Max(140f, finalBounds.DesiredHeight - 40f));
        float dx = finalBounds.ActualX + (finalBounds.DesiredWidth - dw) * 0.5f;
        float dy = finalBounds.ActualY + (finalBounds.DesiredHeight - dh) * 0.5f;

        _body?.Measure(dw - 32f, dh - 96f);
        _body?.Arrange(new LayoutBox(dw - 32f, dh - 96f, dx + 16f, dy + 44f));

        float btnY = dy + dh - 44f;
        float okX = dx + dw - 16f - _okButton.Width;
        _okButton.Measure(100f, 40f);
        _okButton.Arrange(new LayoutBox(_okButton.Width, _okButton.Height, okX, btnY));
        if (_cancelButton != null)
        {
            _cancelButton.Measure(100f, 40f);
            _cancelButton.Arrange(new LayoutBox(_cancelButton.Width, _cancelButton.Height, okX - 10f - _cancelButton.Width, btnY));
        }
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        if (virtualKey == 0x1B && CloseOnEscape) { CloseWithResult(false); return true; }
        if (virtualKey == 0x0D) { CloseWithResult(true); return true; }
        return true; // Trap keys inside modal
    }

    public override VisualNode? HitTest(float px, float py)
    {
        if (!IsVisible) return null;
        if (_okButton.HitTest(px, py) is { } hOk) return hOk;
        if (_cancelButton?.HitTest(px, py) is { } hCancel) return hCancel;
        if (_body?.HitTest(px, py) is { } hBody) return hBody;
        return this; // Modal backdrop absorbs background clicks
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        if (!IsVisible) return;
        _path.Clear();
        _path.AddRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight);
        canvas.FillPath(_path, new Paint(new Rgba32(0, 0, 0, 150), PaintStyle.Fill));

        float dw = MathF.Min(DialogWidth, MathF.Max(200f, Bounds.DesiredWidth - 40f));
        float dh = MathF.Min(DialogHeight, MathF.Max(140f, Bounds.DesiredHeight - 40f));
        float dx = Bounds.ActualX + (Bounds.DesiredWidth - dw) * 0.5f;
        float dy = Bounds.ActualY + (Bounds.DesiredHeight - dh) * 0.5f;

        _path.Clear();
        _path.AddRoundedRect(dx, dy, dw, dh, 8f);
        canvas.FillPath(_path, new Paint(GlacierTheme.SurfaceElevated.ToRgba32(), PaintStyle.Fill));
        canvas.DrawPath(_path, new Paint(GlacierTheme.Border.ToRgba32(), PaintStyle.Stroke, 1.5f));

        canvas.DrawText(Title.AsSpan(), dx + 16f, dy + 26f, FontCache.Get(15f, bold: true),
            new Paint(GlacierTheme.TextPrimary.ToRgba32(), PaintStyle.Fill));

        _body?.Render(canvas);
        _okButton.Render(canvas);
        _cancelButton?.Render(canvas);
    }
}

/// <summary>
/// Native AOT-compatible OS file open/save dialog wrapper using Win32 <c>comdlg32.dll</c> on Windows.
/// </summary>
public static unsafe partial class NativeFileDialog
{
    private const uint OFN_PATHMUSTEXIST = 0x00000800;
    private const uint OFN_FILEMUSTEXIST = 0x00001000;
    private const uint OFN_OVERWRITEPROMPT = 0x00000002;
    private const uint OFN_NOCHANGEDIR = 0x00000008;

    [StructLayout(LayoutKind.Sequential)]
    private struct OPENFILENAMEW
    {
        public uint lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public char* lpstrFilter;
        public char* lpstrCustomFilter;
        public uint nMaxCustFilter;
        public uint nFilterIndex;
        public char* lpstrFile;
        public uint nMaxFile;
        public char* lpstrFileTitle;
        public uint nMaxFileTitle;
        public char* lpstrInitialDir;
        public char* lpstrTitle;
        public uint Flags;
        public ushort nFileOffset;
        public ushort nFileExtension;
        public char* lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public char* lpTemplateName;
        public IntPtr pvReserved;
        public uint dwReserved;
        public uint FlagsEx;
    }

    [LibraryImport("comdlg32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetOpenFileNameW(ref OPENFILENAMEW lpofn);

    [LibraryImport("comdlg32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSaveFileNameW(ref OPENFILENAMEW lpofn);

    public static string? ShowOpenFile(IntPtr ownerHwnd, string title = "Open File", string? filter = "All Files\0*.*\0\0")
        => ShowDialog(ownerHwnd, title, filter, save: false);

    public static string? ShowSaveFile(IntPtr ownerHwnd, string title = "Save File", string? filter = "All Files\0*.*\0\0")
        => ShowDialog(ownerHwnd, title, filter, save: true);

    private static string? ShowDialog(IntPtr ownerHwnd, string title, string? filter, bool save)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("NativeFileDialog requires Windows (comdlg32.dll) in this build.");
        }

        char* fileBuf = stackalloc char[1024];
        fileBuf[0] = '\0';

        fixed (char* pFilter = filter)
        fixed (char* pTitle = title)
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = ownerHwnd,
                lpstrFilter = pFilter,
                lpstrFile = fileBuf,
                nMaxFile = 1024,
                lpstrTitle = pTitle,
                Flags = OFN_NOCHANGEDIR | (save ? OFN_OVERWRITEPROMPT : (OFN_PATHMUSTEXIST | OFN_FILEMUSTEXIST))
            };

            bool ok = save ? GetSaveFileNameW(ref ofn) : GetOpenFileNameW(ref ofn);
            return ok ? Marshal.PtrToStringUni((IntPtr)fileBuf) : null;
        }
    }
}
