namespace Glacier.Desktop.UI.Controls;

using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.Text;
using Glacier.Desktop.UI;
using Glacier.Graphics;

/// <summary>
/// Text block control supporting zero-alloc cached fonts, OpenType multi-line wrapping, and alignment.
/// </summary>
public class TextBlock : VisualNode
{
    private string _text = string.Empty;
    private float _fontSize = 14f;
    private bool _isBold;
    private bool _textWrapping;
    private TextAlignment _alignment = TextAlignment.Left;
    private string _fontFamily = "Sans-Serif";
    private TextLayout? _layout;

    public string Text
    {
        get => _text;
        set
        {
            string next = value ?? string.Empty;
            if (!string.Equals(_text, next, StringComparison.Ordinal))
            {
                _text = next;
                InvalidateMeasure();
            }
        }
    }

    public float FontSize
    {
        get => _fontSize;
        set { _fontSize = MathF.Max(1f, value); InvalidateMeasure(); }
    }

    public string FontFamily
    {
        get => _fontFamily;
        set { _fontFamily = value ?? "Sans-Serif"; InvalidateMeasure(); }
    }

    public Color4 TextColor { get; set; } = Color4.White;

    public bool IsBold
    {
        get => _isBold;
        set { if (_isBold != value) { _isBold = value; InvalidateMeasure(); } }
    }

    public bool TextWrapping
    {
        get => _textWrapping;
        set { if (_textWrapping != value) { _textWrapping = value; InvalidateMeasure(); } }
    }

    public TextAlignment TextAlignment
    {
        get => _alignment;
        set { if (_alignment != value) { _alignment = value; InvalidateVisual(); } }
    }

    public TextBlock(string text = "")
    {
        _text = text ?? string.Empty;
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        if (_textWrapping || _text.Contains('\n'))
        {
            _layout ??= new TextLayout();
            float maxTextW = !float.IsNaN(Width) && Width > 0
                ? MathF.Max(1f, Width - Padding.Horizontal)
                : MathF.Max(1f, availableWidth - Margin.Horizontal - Padding.Horizontal);
            _layout.Build(_text, _fontSize, _fontFamily, _isBold, maxTextW, _textWrapping, _alignment);

            float rawW = !float.IsNaN(Width) && Width > 0 ? Width : _layout.MeasuredWidth + Margin.Horizontal + Padding.Horizontal;
            float rawH = !float.IsNaN(Height) && Height > 0 ? Height : _layout.MeasuredHeight + Margin.Vertical + Padding.Vertical;
            var (cw, ch) = ClampDesiredSize(rawW, rawH);
            Bounds.DesiredWidth = cw;
            Bounds.DesiredHeight = ch;
        }
        else
        {
            var font = FontCache.Get(_fontSize, _fontFamily, bold: _isBold);
            float textW = font.MeasureText(_text.AsSpan());
            float rawW = !float.IsNaN(Width) && Width > 0 ? Width : textW + Margin.Horizontal + Padding.Horizontal;
            float rawH = !float.IsNaN(Height) && Height > 0 ? Height : _fontSize * 1.35f + Margin.Vertical + Padding.Vertical;
            var (cw, ch) = ClampDesiredSize(rawW, rawH);
            Bounds.DesiredWidth = cw;
            Bounds.DesiredHeight = ch;
        }
        DirtyFlags &= ~VisualDirtyFlags.Measure;
    }

    public override void Render(IGraphicsCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f || string.IsNullOrEmpty(_text))
        {
            DirtyFlags &= ~VisualDirtyFlags.Visual;
            return;
        }
        base.Render(canvas);

        var font = FontCache.Get(_fontSize, _fontFamily, bold: _isBold);
        var paint = new Paint(ApplyOpacity(TextColor).ToRgba32(), PaintStyle.Fill);
        float baseX = Bounds.ActualX + Padding.Left;
        float innerW = MathF.Max(0f, Bounds.DesiredWidth - Padding.Horizontal);

        if ((_textWrapping || _text.Contains('\n')) && _layout != null)
        {
            for (int i = 0; i < _layout.Lines.Count; i++)
            {
                var line = _layout.Lines[i];
                if (line.CharLength <= 0) continue;
                float alignX = _alignment switch
                {
                    TextAlignment.Center => MathF.Max(0f, (innerW - line.Width) * 0.5f),
                    TextAlignment.Right => MathF.Max(0f, innerW - line.Width),
                    _ => 0f
                };
                ReadOnlySpan<char> lineSpan = _text.AsSpan(line.StartCharIndex, line.CharLength);
                canvas.DrawText(lineSpan, baseX + alignX, Bounds.ActualY + Padding.Top + line.Y + _fontSize, font, paint);
            }
        }
        else
        {
            float alignX = 0f;
            if (_alignment != TextAlignment.Left)
            {
                float textW = font.MeasureText(_text.AsSpan());
                alignX = _alignment == TextAlignment.Center
                    ? MathF.Max(0f, (innerW - textW) * 0.5f)
                    : MathF.Max(0f, innerW - textW);
            }
            canvas.DrawText(_text.AsSpan(), baseX + alignX, Bounds.ActualY + Padding.Top + _fontSize, font, paint);
        }
    }
}
