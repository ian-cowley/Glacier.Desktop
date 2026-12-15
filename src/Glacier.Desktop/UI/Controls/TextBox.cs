namespace Glacier.Desktop.UI.Controls;

using System;
using System.Collections.Generic;
using Glacier.Desktop.Layout;
using Glacier.Desktop.Text;
using Glacier.Desktop.UI;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;
using Glacier.Graphics.Vector;

/// <summary>
/// Full-featured editable single/multi-line text input control with cluster-accurate hit-testing,
/// selection ranges, undo/redo history, <see cref="IClipboard"/> copy/cut/paste, password masking,
/// and Win32 IME composition preview.
/// </summary>
public class TextBox : VisualNode
{
    private string _text = string.Empty;
    private int _caretIndex;
    private int _selectionAnchor = -1;
    private float _fontSize = 13f;
    private float _scrollX;
    private float _scrollY;
    private string _imeComposition = string.Empty;
    private bool _isSelecting;

    private readonly Stack<(string Text, int Caret)> _undoStack = new();
    private readonly Stack<(string Text, int Caret)> _redoStack = new();
    private readonly TextLayout _layout = new();
    private readonly VectorPath _boxPath = new(24);
    private readonly VectorPath _clipPath = new(4);
    private readonly VectorPath _selPath = new(8);

    public string Text
    {
        get => _text;
        set
        {
            string next = value ?? string.Empty;
            if (!string.Equals(_text, next, StringComparison.Ordinal))
            {
                _text = next;
                _caretIndex = Math.Clamp(_caretIndex, 0, _text.Length);
                ClearSelection();
                InvalidateMeasure();
                TextChanged?.Invoke(_text);
            }
        }
    }

    public string HintText { get; set; } = string.Empty;
    public bool AcceptsReturn { get; set; }
    public bool IsReadOnly { get; set; }
    public bool IsPassword { get; set; }
    public float CornerRadius { get; set; } = 5f;
    public float FontSize
    {
        get => _fontSize;
        set { _fontSize = MathF.Max(1f, value); InvalidateMeasure(); }
    }

    public int CaretIndex
    {
        get => _caretIndex;
        set => _caretIndex = Math.Clamp(value, 0, _text.Length);
    }

    public int SelectionStart => HasSelection ? Math.Min(_caretIndex, _selectionAnchor) : _caretIndex;
    public int SelectionLength => HasSelection ? Math.Abs(_caretIndex - _selectionAnchor) : 0;
    public bool HasSelection => _selectionAnchor >= 0 && _selectionAnchor != _caretIndex;
    public string SelectedText => HasSelection ? _text.Substring(SelectionStart, SelectionLength) : string.Empty;

    public IClipboard? Clipboard { get; set; }

    public event Action<string>? TextChanged;
    public event Action<string>? Submitted;

    public TextBox(string initialText = "")
    {
        _text = initialText ?? string.Empty;
        _caretIndex = _text.Length;
        BackgroundColor = GlacierTheme.SurfaceInput;
        Padding = new Thickness(8f, 6f);
        Focusable = true;
        Height = 32f;
    }

    public void SelectAll()
    {
        _selectionAnchor = 0;
        _caretIndex = _text.Length;
        InvalidateVisual();
    }

    public void ClearSelection() => _selectionAnchor = -1;

    private string GetDisplayText()
    {
        string baseText = IsPassword ? new string('*', _text.Length) : _text;
        if (string.IsNullOrEmpty(_imeComposition)) return baseText;
        return baseText.Insert(_caretIndex, _imeComposition);
    }

    private void RebuildLayout()
    {
        string display = GetDisplayText();
        float maxW = AcceptsReturn ? MathF.Max(20f, Bounds.DesiredWidth - Padding.Horizontal) : float.PositiveInfinity;
        _layout.Build(display, _fontSize, "Sans-Serif", bold: false, maxW, wrap: AcceptsReturn);
    }

    public override CursorKind GetPreferredCursor(float px, float py) => CursorKind.IBeam;

    public override (float X, float Y, float Height)? GetCaretScreenRect()
    {
        RebuildLayout();
        var (cx, cy, ch) = _layout.GetCaretRect(_caretIndex + _imeComposition.Length);
        return (Bounds.ActualX + Padding.Left + cx - _scrollX, Bounds.ActualY + Padding.Top + cy - _scrollY, ch);
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        float rawW = !float.IsNaN(Width) && Width > 0 ? Width : MathF.Min(260f, MathF.Max(80f, availableWidth - Margin.Horizontal));
        float rawH = !float.IsNaN(Height) && Height > 0 ? Height : (AcceptsReturn ? 96f : _fontSize * 1.4f + Padding.Vertical + 4f);
        var (cw, ch) = ClampDesiredSize(rawW, rawH);
        Bounds.DesiredWidth = cw;
        Bounds.DesiredHeight = ch;
        DirtyFlags &= ~VisualDirtyFlags.Measure;
    }

    public override bool OnPointerDown(float px, float py, int button, int clickCount = 1)
    {
        if (!IsEnabled || button != 0) return false;
        RebuildLayout();

        if (clickCount >= 2 && _text.Length > 0)
        {
            SelectWordAt(_caretIndex);
            return true;
        }

        float lx = px - (Bounds.ActualX + Padding.Left) + _scrollX;
        float ly = py - (Bounds.ActualY + Padding.Top) + _scrollY;
        var hit = _layout.HitTestPoint(lx, ly);
        _caretIndex = Math.Clamp(hit.TextIndex, 0, _text.Length);
        _selectionAnchor = _caretIndex;
        _isSelecting = true;
        InvalidateVisual();
        return true;
    }

    public override bool OnPointerMove(float px, float py, bool isLeftButtonDown)
    {
        if (!_isSelecting || !isLeftButtonDown) return false;
        RebuildLayout();
        float lx = px - (Bounds.ActualX + Padding.Left) + _scrollX;
        float ly = py - (Bounds.ActualY + Padding.Top) + _scrollY;
        var hit = _layout.HitTestPoint(lx, ly);
        _caretIndex = Math.Clamp(hit.TextIndex, 0, _text.Length);
        EnsureCaretVisible();
        InvalidateVisual();
        return true;
    }

    public override bool OnPointerUp(float px, float py, int button)
    {
        if (_isSelecting)
        {
            _isSelecting = false;
            if (_selectionAnchor == _caretIndex) ClearSelection();
            return true;
        }
        return false;
    }

    private void SelectWordAt(int index)
    {
        index = Math.Clamp(index, 0, _text.Length);
        int start = index;
        int end = index;
        while (start > 0 && !char.IsWhiteSpace(_text[start - 1])) start--;
        while (end < _text.Length && !char.IsWhiteSpace(_text[end])) end++;
        _selectionAnchor = start;
        _caretIndex = end;
        InvalidateVisual();
    }

    public override bool OnTextInput(int codePoint)
    {
        if (!IsEnabled || IsReadOnly) return false;
        if (codePoint < 0x20 || codePoint == 0x7F) return false;

        string inserted = char.ConvertFromUtf32(codePoint);
        InsertText(inserted);
        return true;
    }

    public override bool OnImeComposition(string? text, bool isCommit)
    {
        if (!IsEnabled || IsReadOnly) return false;
        if (isCommit)
        {
            _imeComposition = string.Empty;
            if (!string.IsNullOrEmpty(text)) InsertText(text);
            return true;
        }
        _imeComposition = text ?? string.Empty;
        InvalidateVisual();
        return true;
    }

    public override bool OnKeyDown(int virtualKey, InputModifiers modifiers)
    {
        if (!IsEnabled) return false;
        bool ctrl = (modifiers & InputModifiers.Control) != 0;
        bool shift = (modifiers & InputModifiers.Shift) != 0;

        if (ctrl)
        {
            switch (virtualKey)
            {
                case 0x41: SelectAll(); return true; // Ctrl+A
                case 0x43: CopySelection(); return true; // Ctrl+C
                case 0x58: if (!IsReadOnly) { CopySelection(); DeleteSelection(); } return true; // Ctrl+X
                case 0x56: if (!IsReadOnly) PasteFromClipboard(); return true; // Ctrl+V
                case 0x5A: if (!IsReadOnly) Undo(); return true; // Ctrl+Z
                case 0x59: if (!IsReadOnly) Redo(); return true; // Ctrl+Y
            }
        }

        switch (virtualKey)
        {
            case 0x25: MoveCaret(-1, shift); return true; // Left
            case 0x27: MoveCaret(+1, shift); return true; // Right
            case 0x24: MoveCaretTo(0, shift); return true; // Home
            case 0x23: MoveCaretTo(_text.Length, shift); return true; // End
            case 0x08: if (!IsReadOnly) Backspace(); return true; // Backspace
            case 0x2E: if (!IsReadOnly) DeleteForward(); return true; // Delete
            case 0x0D: // Enter
                if (AcceptsReturn && !IsReadOnly) InsertText("\n");
                else Submitted?.Invoke(_text);
                return true;
        }

        return false;
    }

    public void InsertText(string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        PushUndo();
        if (HasSelection) DeleteSelectionInternal();
        _text = _text.Insert(_caretIndex, s);
        _caretIndex += s.Length;
        EnsureCaretVisible();
        InvalidateVisual();
        TextChanged?.Invoke(_text);
    }

    private void Backspace()
    {
        if (HasSelection)
        {
            PushUndo();
            DeleteSelectionInternal();
            EnsureCaretVisible();
            InvalidateVisual();
            TextChanged?.Invoke(_text);
        }
        else if (_caretIndex > 0)
        {
            PushUndo();
            int removeLen = (_caretIndex >= 2 && char.IsLowSurrogate(_text[_caretIndex - 1]) && char.IsHighSurrogate(_text[_caretIndex - 2])) ? 2 : 1;
            _text = _text.Remove(_caretIndex - removeLen, removeLen);
            _caretIndex -= removeLen;
            EnsureCaretVisible();
            InvalidateVisual();
            TextChanged?.Invoke(_text);
        }
    }

    private void DeleteForward()
    {
        if (HasSelection)
        {
            PushUndo();
            DeleteSelectionInternal();
            EnsureCaretVisible();
            InvalidateVisual();
            TextChanged?.Invoke(_text);
        }
        else if (_caretIndex < _text.Length)
        {
            PushUndo();
            int removeLen = (_caretIndex + 1 < _text.Length && char.IsHighSurrogate(_text[_caretIndex]) && char.IsLowSurrogate(_text[_caretIndex + 1])) ? 2 : 1;
            _text = _text.Remove(_caretIndex, removeLen);
            EnsureCaretVisible();
            InvalidateVisual();
            TextChanged?.Invoke(_text);
        }
    }

    private void DeleteSelection()
    {
        if (!HasSelection) return;
        PushUndo();
        DeleteSelectionInternal();
        EnsureCaretVisible();
        InvalidateVisual();
        TextChanged?.Invoke(_text);
    }

    private void DeleteSelectionInternal()
    {
        int start = SelectionStart;
        int len = SelectionLength;
        _text = _text.Remove(start, len);
        _caretIndex = start;
        ClearSelection();
    }

    private void MoveCaret(int delta, bool extendSelection)
    {
        int target = Math.Clamp(_caretIndex + delta, 0, _text.Length);
        MoveCaretTo(target, extendSelection);
    }

    private void MoveCaretTo(int target, bool extendSelection)
    {
        if (extendSelection)
        {
            if (_selectionAnchor < 0) _selectionAnchor = _caretIndex;
        }
        else
        {
            ClearSelection();
        }
        _caretIndex = Math.Clamp(target, 0, _text.Length);
        EnsureCaretVisible();
        InvalidateVisual();
    }

    private void CopySelection()
    {
        if (!HasSelection || IsPassword) return;
        (Clipboard ??= ClipboardFactory.Create()).SetText(SelectedText);
    }

    private void PasteFromClipboard()
    {
        string? clip = (Clipboard ??= ClipboardFactory.Create()).GetText();
        if (string.IsNullOrEmpty(clip)) return;
        if (!AcceptsReturn)
        {
            clip = clip.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        }
        InsertText(clip);
    }

    private void PushUndo()
    {
        _undoStack.Push((_text, _caretIndex));
        _redoStack.Clear();
    }

    public void Undo()
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Push((_text, _caretIndex));
        var prev = _undoStack.Pop();
        _text = prev.Text;
        _caretIndex = Math.Clamp(prev.Caret, 0, _text.Length);
        ClearSelection();
        InvalidateVisual();
        TextChanged?.Invoke(_text);
    }

    public void Redo()
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Push((_text, _caretIndex));
        var next = _redoStack.Pop();
        _text = next.Text;
        _caretIndex = Math.Clamp(next.Caret, 0, _text.Length);
        ClearSelection();
        InvalidateVisual();
        TextChanged?.Invoke(_text);
    }

    private void EnsureCaretVisible()
    {
        RebuildLayout();
        var (cx, cy, ch) = _layout.GetCaretRect(_caretIndex);
        float innerW = MathF.Max(1f, Bounds.DesiredWidth - Padding.Horizontal);
        float innerH = MathF.Max(1f, Bounds.DesiredHeight - Padding.Vertical);
        if (cx - _scrollX > innerW - 4f) _scrollX = cx - innerW + 8f;
        else if (cx - _scrollX < 0f) _scrollX = MathF.Max(0f, cx - 8f);
        if (cy + ch - _scrollY > innerH) _scrollY = cy + ch - innerH;
        else if (cy - _scrollY < 0f) _scrollY = MathF.Max(0f, cy);
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        DirtyFlags &= ~VisualDirtyFlags.Visual;
        if (!IsVisible || Opacity <= 0.001f) return;

        _boxPath.Clear();
        _boxPath.AddRoundedRect(Bounds.ActualX, Bounds.ActualY, Bounds.DesiredWidth, Bounds.DesiredHeight, CornerRadius);
        canvas.FillPath(_boxPath, new Paint(ApplyOpacity(BackgroundColor).ToRgba32(), PaintStyle.Fill));
        Color4 border = IsFocused ? GlacierTheme.BorderFocus : GlacierTheme.Border;
        canvas.DrawPath(_boxPath, new Paint(ApplyOpacity(border).ToRgba32(), PaintStyle.Stroke, IsFocused ? 1.5f : 1f));

        RebuildLayout();

        float textOriginX = Bounds.ActualX + Padding.Left - _scrollX;
        float textOriginY = Bounds.ActualY + Padding.Top - _scrollY;
        var font = FontCache.Get(_fontSize);

        canvas.Save();
        _clipPath.Clear();
        _clipPath.AddRect(Bounds.ActualX + 2f, Bounds.ActualY + 2f, MathF.Max(0f, Bounds.DesiredWidth - 4f), MathF.Max(0f, Bounds.DesiredHeight - 4f));
        canvas.ClipPath(_clipPath);

        if (HasSelection && IsFocused)
        {
            Span<RectF> selRects = stackalloc RectF[32];
            int count = _layout.HitTestRange(SelectionStart, SelectionLength, selRects);
            var selPaint = new Paint(GlacierTheme.SelectionBg.ToRgba32(), PaintStyle.Fill);
            for (int i = 0; i < count; i++)
            {
                _selPath.Clear();
                _selPath.AddRect(textOriginX + selRects[i].X, textOriginY + selRects[i].Y, selRects[i].Width, selRects[i].Height);
                canvas.FillPath(_selPath, selPaint);
            }
        }

        string display = GetDisplayText();
        if (string.IsNullOrEmpty(display) && !string.IsNullOrEmpty(HintText))
        {
            var phPaint = new Paint(GlacierTheme.TextDisabled.ToRgba32(), PaintStyle.Fill);
            canvas.DrawText(HintText.AsSpan(), textOriginX, textOriginY + _fontSize, font, phPaint);
        }
        else if (!string.IsNullOrEmpty(display))
        {
            var textPaint = new Paint(ApplyOpacity(IsEnabled ? GlacierTheme.TextPrimary : GlacierTheme.TextDisabled).ToRgba32(), PaintStyle.Fill);
            for (int i = 0; i < _layout.Lines.Count; i++)
            {
                var line = _layout.Lines[i];
                if (line.CharLength <= 0) continue;
                canvas.DrawText(display.AsSpan(line.StartCharIndex, line.CharLength), textOriginX, textOriginY + line.Y + _fontSize, font, textPaint);
            }
        }

        if (IsFocused)
        {
            var (cx, cy, ch) = _layout.GetCaretRect(_caretIndex + _imeComposition.Length);
            _selPath.Clear();
            _selPath.AddRect(textOriginX + cx, textOriginY + cy + 1f, 1.5f, MathF.Max(10f, ch - 2f));
            canvas.FillPath(_selPath, new Paint(GlacierTheme.Accent.ToRgba32(), PaintStyle.Fill));
        }

        canvas.Restore();
    }
}
