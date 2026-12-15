namespace Glacier.Desktop.Text;

using System;
using System.Collections.Generic;
using Glacier.Graphics;
using Glacier.Graphics.Text;
using Glacier.Graphics.Vector;

public enum TextAlignment : byte
{
    Left = 0,
    Center = 1,
    Right = 2
}

public readonly record struct TextHitResult(
    int TextIndex,
    bool IsTrailing,
    float CaretX,
    float CaretY,
    float LineHeight);

public sealed class TextLineInfo
{
    public int StartCharIndex { get; init; }
    public int CharLength { get; init; }
    public int GlyphStart { get; init; }
    public int GlyphCount { get; init; }
    public float Width { get; init; }
    public float Y { get; init; }
    public float Height { get; init; }
    public float BaselineOffset { get; init; }
}

/// <summary>
/// Multi-line text layout engine supporting OpenType shaping (<see cref="OpenTypeShaper"/>),
/// word-wrapping, newline breaks, BiDi RTL run reordering, alignment,
/// and cluster-accurate caret/selection hit-testing (<see cref="HitTestPoint"/> / <see cref="HitTestRange"/>).
/// </summary>
public sealed class TextLayout
{
    private readonly List<TextLineInfo> _lines = new();
    private ShapedGlyph[] _glyphs = Array.Empty<ShapedGlyph>();
    private float[] _glyphX = Array.Empty<float>();
    private int _glyphCount;
    private string _text = string.Empty;
    private float _fontSize = 14f;
    private float _lineHeight = 19f;
    private float _measuredWidth;
    private float _measuredHeight;
    private TextAlignment _alignment;

    public IReadOnlyList<TextLineInfo> Lines => _lines;
    public ReadOnlySpan<ShapedGlyph> Glyphs => _glyphs.AsSpan(0, _glyphCount);
    public float MeasuredWidth => _measuredWidth;
    public float MeasuredHeight => _measuredHeight;
    public float LineHeight => _lineHeight;

    public void Build(
        string text,
        float fontSize,
        string familyName = "Sans-Serif",
        bool bold = false,
        float maxWidth = float.PositiveInfinity,
        bool wrap = true,
        TextAlignment alignment = TextAlignment.Left)
    {
        _text = text ?? string.Empty;
        _fontSize = MathF.Max(1f, fontSize);
        _alignment = alignment;
        _lines.Clear();
        _glyphCount = 0;

        FontCollection.Default.TryGetFace(familyName, bold, out TrueTypeFont? face, out byte[]? fontBytes);
        _lineHeight = face != null
            ? MathF.Max(_fontSize * 1.35f, ((face.Ascender - face.Descender + face.LineGap) / (float)Math.Max((ushort)1, face.UnitsPerEm)) * _fontSize)
            : _fontSize * 1.35f;
        float baseline = face != null
            ? (face.Ascender / (float)Math.Max((ushort)1, face.UnitsPerEm)) * _fontSize
            : _fontSize * 0.85f;

        if (_text.Length == 0)
        {
            _lines.Add(new TextLineInfo
            {
                StartCharIndex = 0,
                CharLength = 0,
                GlyphStart = 0,
                GlyphCount = 0,
                Width = 0f,
                Y = 0f,
                Height = _lineHeight,
                BaselineOffset = baseline
            });
            _measuredWidth = 0f;
            _measuredHeight = _lineHeight;
            return;
        }

        if (_glyphs.Length < _text.Length)
        {
            _glyphs = new ShapedGlyph[Math.Max(_text.Length, 64)];
            _glyphX = new float[_glyphs.Length];
        }

        float curY = 0f;
        float maxLineW = 0f;
        int idx = 0;

        while (idx <= _text.Length)
        {
            int hardEnd = _text.IndexOf('\n', idx);
            bool hasNewline = hardEnd >= 0;
            if (!hasNewline) hardEnd = _text.Length;

            int paraLen = hardEnd - idx;
            if (paraLen > 0 && _text[hardEnd - 1] == '\r') paraLen--;

            if (paraLen == 0)
            {
                _lines.Add(new TextLineInfo
                {
                    StartCharIndex = idx,
                    CharLength = 0,
                    GlyphStart = _glyphCount,
                    GlyphCount = 0,
                    Width = 0f,
                    Y = curY,
                    Height = _lineHeight,
                    BaselineOffset = baseline
                });
                curY += _lineHeight;
            }
            else
            {
                ReadOnlySpan<char> paraSpan = _text.AsSpan(idx, paraLen);
                int shapedLen = OpenTypeShaper.Shared.Shape(paraSpan, face, fontBytes, _fontSize, _glyphs.AsSpan(_glyphCount));
                for (int k = 0; k < shapedLen; k++)
                {
                    var g = _glyphs[_glyphCount + k];
                    _glyphs[_glyphCount + k] = g with { ClusterIndex = g.ClusterIndex + idx };
                }

                // Wrap paragraph glyphs into lines
                int gCursor = 0;
                while (gCursor < shapedLen)
                {
                    int lineStartGlyph = _glyphCount + gCursor;
                    float w = 0f;
                    int lastBreakGlyph = -1;
                    float widthAtBreak = 0f;
                    int gEnd = gCursor;

                    while (gEnd < shapedLen)
                    {
                        ref readonly var g = ref _glyphs[_glyphCount + gEnd];
                        if (wrap && !float.IsInfinity(maxWidth) && gEnd > gCursor && w + g.AdvanceX > maxWidth + 0.01f)
                        {
                            if (lastBreakGlyph > gCursor)
                            {
                                gEnd = lastBreakGlyph;
                                w = widthAtBreak;
                            }
                            break;
                        }
                        w += g.AdvanceX;
                        char ch = _text[g.ClusterIndex];
                        if (char.IsWhiteSpace(ch) || ch == '-' || ch == '/')
                        {
                            lastBreakGlyph = gEnd + 1;
                            widthAtBreak = w;
                        }
                        gEnd++;
                    }

                    int lineGlyphCount = gEnd - gCursor;
                    int startChar = _glyphs[lineStartGlyph].ClusterIndex;
                    int endChar = gEnd < shapedLen ? _glyphs[_glyphCount + gEnd].ClusterIndex : (idx + paraLen);

                    float alignOffset = 0f;
                    if (!float.IsInfinity(maxWidth))
                    {
                        alignOffset = _alignment switch
                        {
                            TextAlignment.Center => MathF.Max(0f, (maxWidth - w) * 0.5f),
                            TextAlignment.Right => MathF.Max(0f, maxWidth - w),
                            _ => 0f
                        };
                    }

                    // Basic BiDi visual reordering for RTL segments inside this line
                    ReorderRtlSegmentIfPresent(_glyphs.AsSpan(lineStartGlyph, lineGlyphCount));

                    float px = alignOffset;
                    for (int k = 0; k < lineGlyphCount; k++)
                    {
                        _glyphX[lineStartGlyph + k] = px;
                        px += _glyphs[lineStartGlyph + k].AdvanceX;
                    }

                    _lines.Add(new TextLineInfo
                    {
                        StartCharIndex = startChar,
                        CharLength = Math.Max(0, endChar - startChar),
                        GlyphStart = lineStartGlyph,
                        GlyphCount = lineGlyphCount,
                        Width = w,
                        Y = curY,
                        Height = _lineHeight,
                        BaselineOffset = baseline
                    });

                    maxLineW = MathF.Max(maxLineW, w);
                    curY += _lineHeight;
                    gCursor = gEnd;
                }

                _glyphCount += shapedLen;
            }

            if (!hasNewline) break;
            idx = hardEnd + 1;
        }

        _measuredWidth = maxLineW;
        _measuredHeight = MathF.Max(_lineHeight, curY);
    }

    private void ReorderRtlSegmentIfPresent(Span<ShapedGlyph> lineGlyphs)
    {
        bool hasRtl = false;
        for (int i = 0; i < lineGlyphs.Length; i++)
        {
            if (IsRtlChar(_text[lineGlyphs[i].ClusterIndex]))
            {
                hasRtl = true;
                break;
            }
        }
        if (!hasRtl) return;

        int start = -1;
        for (int i = 0; i <= lineGlyphs.Length; i++)
        {
            bool rtl = i < lineGlyphs.Length && IsRtlChar(_text[lineGlyphs[i].ClusterIndex]);
            if (rtl && start < 0) start = i;
            else if (!rtl && start >= 0)
            {
                lineGlyphs[start..i].Reverse();
                start = -1;
            }
        }
    }

    private static bool IsRtlChar(char c) =>
        (c >= '\u0590' && c <= '\u08FF') || (c >= '\uFB50' && c <= '\uFEFF');

    public TextHitResult HitTestPoint(float x, float y)
    {
        if (_lines.Count == 0)
        {
            return new TextHitResult(0, false, 0f, 0f, _lineHeight);
        }

        int lineIdx = Math.Clamp((int)MathF.Floor(y / _lineHeight), 0, _lines.Count - 1);
        var line = _lines[lineIdx];

        if (line.GlyphCount == 0)
        {
            return new TextHitResult(line.StartCharIndex, false, 0f, line.Y, line.Height);
        }

        for (int i = 0; i < line.GlyphCount; i++)
        {
            int gIdx = line.GlyphStart + i;
            float gx = _glyphX[gIdx];
            float adv = _glyphs[gIdx].AdvanceX;
            if (x < gx + adv * 0.5f)
            {
                return new TextHitResult(_glyphs[gIdx].ClusterIndex, false, gx, line.Y, line.Height);
            }
        }

        int lastG = line.GlyphStart + line.GlyphCount - 1;
        float endX = _glyphX[lastG] + _glyphs[lastG].AdvanceX;
        int endTextIdx = Math.Min(_text.Length, _glyphs[lastG].ClusterIndex + _glyphs[lastG].CodeUnitLength);
        return new TextHitResult(endTextIdx, true, endX, line.Y, line.Height);
    }

    public (float X, float Y, float Height) GetCaretRect(int textIndex)
    {
        textIndex = Math.Clamp(textIndex, 0, _text.Length);
        if (_lines.Count == 0) return (0f, 0f, _lineHeight);

        for (int l = 0; l < _lines.Count; l++)
        {
            var line = _lines[l];
            int lineEnd = line.StartCharIndex + line.CharLength;
            bool isLastLine = l == _lines.Count - 1;
            if (textIndex >= line.StartCharIndex && (textIndex < lineEnd || (isLastLine && textIndex == lineEnd)))
            {
                if (line.GlyphCount == 0) return (0f, line.Y, line.Height);

                for (int i = 0; i < line.GlyphCount; i++)
                {
                    int gIdx = line.GlyphStart + i;
                    ref readonly var g = ref _glyphs[gIdx];
                    if (textIndex <= g.ClusterIndex)
                    {
                        return (_glyphX[gIdx], line.Y, line.Height);
                    }
                    if (textIndex < g.ClusterIndex + g.CodeUnitLength)
                    {
                        float frac = (textIndex - g.ClusterIndex) / (float)g.CodeUnitLength;
                        return (_glyphX[gIdx] + g.AdvanceX * frac, line.Y, line.Height);
                    }
                }
                int last = line.GlyphStart + line.GlyphCount - 1;
                return (_glyphX[last] + _glyphs[last].AdvanceX, line.Y, line.Height);
            }
        }

        var lastLine = _lines[^1];
        return (lastLine.Width, lastLine.Y, lastLine.Height);
    }

    public int HitTestRange(int start, int length, Span<RectF> outRects)
    {
        if (length <= 0 || _lines.Count == 0 || outRects.IsEmpty) return 0;
        int end = Math.Clamp(start + length, 0, _text.Length);
        start = Math.Clamp(start, 0, end);
        if (start == end) return 0;

        int rectCount = 0;
        for (int l = 0; l < _lines.Count && rectCount < outRects.Length; l++)
        {
            var line = _lines[l];
            int lineEnd = line.StartCharIndex + line.CharLength;
            if (end <= line.StartCharIndex || start >= lineEnd) continue;

            int segStart = Math.Max(start, line.StartCharIndex);
            int segEnd = Math.Min(end, lineEnd);

            float x0 = FindXInLine(line, segStart);
            float x1 = FindXInLine(line, segEnd);
            if (x1 < x0) (x0, x1) = (x1, x0);
            outRects[rectCount++] = new RectF(x0, line.Y, MathF.Max(2f, x1 - x0), line.Height);
        }
        return rectCount;
    }

    private float FindXInLine(TextLineInfo line, int textIndex)
    {
        if (line.GlyphCount == 0) return 0f;
        for (int i = 0; i < line.GlyphCount; i++)
        {
            int gIdx = line.GlyphStart + i;
            ref readonly var g = ref _glyphs[gIdx];
            if (textIndex <= g.ClusterIndex) return _glyphX[gIdx];
            if (textIndex < g.ClusterIndex + g.CodeUnitLength)
            {
                return _glyphX[gIdx] + g.AdvanceX * ((textIndex - g.ClusterIndex) / (float)g.CodeUnitLength);
            }
        }
        int last = line.GlyphStart + line.GlyphCount - 1;
        return _glyphX[last] + _glyphs[last].AdvanceX;
    }
}
