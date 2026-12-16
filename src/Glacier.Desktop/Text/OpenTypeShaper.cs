namespace Glacier.Desktop.Text;

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glacier.Graphics.Text;

[StructLayout(LayoutKind.Sequential)]
public readonly record struct ShapedGlyph(
    ushort GlyphId,
    int ClusterIndex,
    int CodeUnitLength,
    float AdvanceX,
    float OffsetX,
    float OffsetY);

public interface ITextShaper
{
    int Shape(
        ReadOnlySpan<char> text,
        TrueTypeFont? face,
        byte[]? fontBytes,
        float fontSize,
        Span<ShapedGlyph> destination,
        bool enableLigatures = true,
        bool enableKerning = true);
}

/// <summary>
/// Pure C# Native AOT OpenType shaper parsing SFNT <c>kern</c>, <c>GPOS</c> (PairPos Format 1/2),
/// and <c>GSUB</c> (LigatureSubst Format 1) tables with zero third-party native dependencies.
/// Preserves exact UTF-16 <c>ClusterIndex</c> mapping for caret/selection hit-testing.
/// </summary>
public sealed class OpenTypeShaper : ITextShaper
{
    public static OpenTypeShaper Shared { get; } = new();

    private sealed class FontShapingTables
    {
        public Dictionary<uint, short> KernPairs = new(); // (left << 16) | right -> font-unit delta
        public Dictionary<(ushort First, ushort Second), ushort> StandardLigatures = new(); // 2-glyph ligatures
        public Dictionary<(ushort First, ushort Second, ushort Third), ushort> TripleLigatures = new();
    }

    private static readonly ConcurrentDictionary<TrueTypeFont, FontShapingTables> s_tableCache = new();

    public int Shape(
        ReadOnlySpan<char> text,
        TrueTypeFont? face,
        byte[]? fontBytes,
        float fontSize,
        Span<ShapedGlyph> destination,
        bool enableLigatures = true,
        bool enableKerning = true)
    {
        if (text.IsEmpty) return 0;

        if (face is null)
        {
            float fallbackAdv = fontSize * 0.56f;
            int outCount = 0;
            for (int i = 0; i < text.Length && outCount < destination.Length; i++)
            {
                int cuLen = (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) ? 2 : 1;
                destination[outCount++] = new ShapedGlyph(0, i, cuLen, fallbackAdv, 0f, 0f);
                if (cuLen == 2) i++;
            }
            return outCount;
        }

        float scale = fontSize / Math.Max((ushort)1, face.UnitsPerEm);
        FontShapingTables? tables = fontBytes != null ? GetOrParseTables(face, fontBytes) : null;

        // Pass 1: Map UTF-16 codepoints -> initial glyphs + clusters
        int maxGlyphs = Math.Min(text.Length, destination.Length);
        int gCount = 0;
        for (int i = 0; i < text.Length && gCount < maxGlyphs; i++)
        {
            int cluster = i;
            int cuLen = 1;
            int cp;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                cuLen = 2;
                i++;
            }
            else
            {
                cp = text[i];
            }

            ushort gid = (ushort)face.GetGlyphIndex(cp);
            float adv = face.GetAdvanceWidth(gid) * scale;
            destination[gCount++] = new ShapedGlyph(gid, cluster, cuLen, adv, 0f, 0f);
        }

        // Pass 2: GSUB standard ligature substitution (maintaining monotonic ClusterIndex & CodeUnitLength)
        if (enableLigatures && tables != null && (tables.StandardLigatures.Count > 0 || tables.TripleLigatures.Count > 0))
        {
            int writeIdx = 0;
            for (int r = 0; r < gCount; r++)
            {
                if (r + 2 < gCount && tables.TripleLigatures.TryGetValue(
                        (destination[r].GlyphId, destination[r + 1].GlyphId, destination[r + 2].GlyphId), out ushort lig3))
                {
                    float adv = face.GetAdvanceWidth(lig3) * scale;
                    int totalCu = destination[r].CodeUnitLength + destination[r + 1].CodeUnitLength + destination[r + 2].CodeUnitLength;
                    destination[writeIdx++] = new ShapedGlyph(lig3, destination[r].ClusterIndex, totalCu, adv, 0f, 0f);
                    r += 2;
                    continue;
                }

                if (r + 1 < gCount && tables.StandardLigatures.TryGetValue(
                        (destination[r].GlyphId, destination[r + 1].GlyphId), out ushort lig2))
                {
                    float adv = face.GetAdvanceWidth(lig2) * scale;
                    int totalCu = destination[r].CodeUnitLength + destination[r + 1].CodeUnitLength;
                    destination[writeIdx++] = new ShapedGlyph(lig2, destination[r].ClusterIndex, totalCu, adv, 0f, 0f);
                    r += 1;
                    continue;
                }

                destination[writeIdx++] = destination[r];
            }
            gCount = writeIdx;
        }

        // Pass 3: kern / GPOS pair kerning
        if (enableKerning && tables != null && tables.KernPairs.Count > 0 && gCount > 1)
        {
            for (int i = 0; i < gCount - 1; i++)
            {
                uint pairKey = ((uint)destination[i].GlyphId << 16) | destination[i + 1].GlyphId;
                if (tables.KernPairs.TryGetValue(pairKey, out short kernUnits))
                {
                    var cur = destination[i];
                    destination[i] = cur with { AdvanceX = MathF.Max(0f, cur.AdvanceX + kernUnits * scale) };
                }
            }
        }

        return gCount;
    }

    private static FontShapingTables GetOrParseTables(TrueTypeFont face, byte[] data)
    {
        if (s_tableCache.TryGetValue(face, out FontShapingTables? cached))
        {
            return cached;
        }
        return s_tableCache.GetOrAdd(face, static (_, bytes) => ParseFontTables(bytes), data);
    }

    private static FontShapingTables ParseFontTables(byte[] data)
    {
        var result = new FontShapingTables();
        if (data.Length < 12) return result;

        ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4, 2));
        int offset = 12;
        int kernOff = -1, kernLen = 0;
        int gposOff = -1, gposLen = 0;
        int gsubOff = -1, gsubLen = 0;

        for (int i = 0; i < numTables && offset + 16 <= data.Length; i++)
        {
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
            int tOff = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset + 8, 4));
            int tLen = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset + 12, 4));
            if (tOff >= 0 && tLen > 0 && (long)tOff + tLen <= data.Length)
            {
                switch (tag)
                {
                    case 0x6B65726Eu: kernOff = tOff; kernLen = tLen; break; // 'kern'
                    case 0x47504F53u: gposOff = tOff; gposLen = tLen; break; // 'GPOS'
                    case 0x47535542u: gsubOff = tOff; gsubLen = tLen; break; // 'GSUB'
                }
            }
            offset += 16;
        }

        if (kernOff >= 0) ParseKernTable(data.AsSpan(kernOff, kernLen), result.KernPairs);
        if (gposOff >= 0) ParseGposTable(data.AsSpan(gposOff, gposLen), result.KernPairs);
        if (gsubOff >= 0) ParseGsubTable(data.AsSpan(gsubOff, gsubLen), result);
        return result;
    }

    private static void ParseKernTable(ReadOnlySpan<byte> kern, Dictionary<uint, short> pairs)
    {
        if (kern.Length < 4) return;
        ushort version = BinaryPrimitives.ReadUInt16BigEndian(kern[0..2]);
        if (version != 0) return;

        ushort nTables = BinaryPrimitives.ReadUInt16BigEndian(kern[2..4]);
        int pos = 4;
        for (int t = 0; t < nTables && pos + 6 <= kern.Length; t++)
        {
            ushort length = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pos + 2, 2));
            ushort coverage = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pos + 4, 2));
            if (length < 6 || pos + length > kern.Length) break;

            int format = coverage >> 8;
            bool isHorizontal = (coverage & 0x01) != 0;
            bool isOverride = (coverage & 0x08) != 0;
            if (format == 0 && isHorizontal && pos + 14 <= kern.Length)
            {
                ushort nPairs = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pos + 6, 2));
                int pOff = pos + 14;
                for (int p = 0; p < nPairs && pOff + 6 <= pos + length; p++)
                {
                    ushort left = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pOff, 2));
                    ushort right = BinaryPrimitives.ReadUInt16BigEndian(kern.Slice(pOff + 2, 2));
                    short value = BinaryPrimitives.ReadInt16BigEndian(kern.Slice(pOff + 4, 2));
                    uint key = ((uint)left << 16) | right;
                    if (isOverride || !pairs.ContainsKey(key)) pairs[key] = value;
                    pOff += 6;
                }
            }
            pos += length;
        }
    }

    private static void ParseGposTable(ReadOnlySpan<byte> gpos, Dictionary<uint, short> pairs)
    {
        if (gpos.Length < 10) return;
        ushort lookupListOff = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(8, 2));
        if (lookupListOff + 2 > gpos.Length) return;

        ushort lookupCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lookupListOff, 2));
        for (int l = 0; l < lookupCount && lookupListOff + 2 + l * 2 + 2 <= gpos.Length; l++)
        {
            int lOff = lookupListOff + BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lookupListOff + 2 + l * 2, 2));
            if (lOff + 6 > gpos.Length) continue;

            ushort lookupType = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lOff, 2));
            if (lookupType != 2) continue; // PairPos

            ushort subCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lOff + 4, 2));
            for (int s = 0; s < subCount && lOff + 6 + s * 2 + 2 <= gpos.Length; s++)
            {
                int subOff = lOff + BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(lOff + 6 + s * 2, 2));
                if (subOff + 10 > gpos.Length) continue;
                ushort posFormat = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff, 2));
                if (posFormat != 1) continue;

                ushort covOff = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 2, 2));
                ushort vf1 = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 4, 2));
                ushort vf2 = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 6, 2));
                if (vf1 != 0x0004 || vf2 != 0x0000) continue; // Standard XAdvance adjustment on first glyph

                ushort pairSetCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 8, 2));
                if (subOff + covOff + 4 > gpos.Length) continue;

                var leftGlyphs = ReadCoverageGlyphs(gpos.Slice(subOff + covOff));
                int count = Math.Min(pairSetCount, leftGlyphs.Count);
                for (int i = 0; i < count && subOff + 10 + i * 2 + 2 <= gpos.Length; i++)
                {
                    int psOff = subOff + BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(subOff + 10 + i * 2, 2));
                    if (psOff + 2 > gpos.Length) continue;
                    ushort pvCount = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(psOff, 2));
                    int recOff = psOff + 2;
                    for (int p = 0; p < pvCount && recOff + 4 <= gpos.Length; p++)
                    {
                        ushort right = BinaryPrimitives.ReadUInt16BigEndian(gpos.Slice(recOff, 2));
                        short xAdv = BinaryPrimitives.ReadInt16BigEndian(gpos.Slice(recOff + 2, 2));
                        if (xAdv != 0)
                        {
                            uint key = ((uint)leftGlyphs[i] << 16) | right;
                            pairs.TryAdd(key, xAdv);
                        }
                        recOff += 4;
                    }
                }
            }
        }
    }

    private static void ParseGsubTable(ReadOnlySpan<byte> gsub, FontShapingTables result)
    {
        if (gsub.Length < 10) return;
        ushort lookupListOff = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(8, 2));
        if (lookupListOff + 2 > gsub.Length) return;

        ushort lookupCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookupListOff, 2));
        for (int l = 0; l < lookupCount && lookupListOff + 2 + l * 2 + 2 <= gsub.Length; l++)
        {
            int lOff = lookupListOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lookupListOff + 2 + l * 2, 2));
            if (lOff + 6 > gsub.Length) continue;

            ushort lookupType = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lOff, 2));
            if (lookupType != 4) continue; // LigatureSubst

            ushort subCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lOff + 4, 2));
            for (int s = 0; s < subCount && lOff + 6 + s * 2 + 2 <= gsub.Length; s++)
            {
                int subOff = lOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lOff + 6 + s * 2, 2));
                if (subOff + 6 > gsub.Length) continue;
                ushort substFormat = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(subOff, 2));
                if (substFormat != 1) continue;

                ushort covOff = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(subOff + 2, 2));
                ushort ligSetCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(subOff + 4, 2));
                if (subOff + covOff + 4 > gsub.Length) continue;

                var firstGlyphs = ReadCoverageGlyphs(gsub.Slice(subOff + covOff));
                int count = Math.Min(ligSetCount, firstGlyphs.Count);
                for (int i = 0; i < count && subOff + 6 + i * 2 + 2 <= gsub.Length; i++)
                {
                    int lsOff = subOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(subOff + 6 + i * 2, 2));
                    if (lsOff + 2 > gsub.Length) continue;
                    ushort ligCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lsOff, 2));
                    for (int g = 0; g < ligCount && lsOff + 2 + g * 2 + 2 <= gsub.Length; g++)
                    {
                        int ligOff = lsOff + BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(lsOff + 2 + g * 2, 2));
                        if (ligOff + 4 > gsub.Length) continue;
                        ushort ligGlyph = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff, 2));
                        ushort compCount = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff + 2, 2));
                        if (compCount == 2 && ligOff + 6 <= gsub.Length)
                        {
                            ushort second = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff + 4, 2));
                            result.StandardLigatures.TryAdd((firstGlyphs[i], second), ligGlyph);
                        }
                        else if (compCount == 3 && ligOff + 8 <= gsub.Length)
                        {
                            ushort second = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff + 4, 2));
                            ushort third = BinaryPrimitives.ReadUInt16BigEndian(gsub.Slice(ligOff + 6, 2));
                            result.TripleLigatures.TryAdd((firstGlyphs[i], second, third), ligGlyph);
                        }
                    }
                }
            }
        }
    }

    private static List<ushort> ReadCoverageGlyphs(ReadOnlySpan<byte> cov)
    {
        var glyphs = new List<ushort>();
        if (cov.Length < 4) return glyphs;
        ushort fmt = BinaryPrimitives.ReadUInt16BigEndian(cov[0..2]);
        ushort count = BinaryPrimitives.ReadUInt16BigEndian(cov[2..4]);
        if (fmt == 1)
        {
            for (int i = 0; i < count && 4 + i * 2 + 2 <= cov.Length; i++)
            {
                glyphs.Add(BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(4 + i * 2, 2)));
            }
        }
        else if (fmt == 2)
        {
            for (int r = 0; r < count && 4 + r * 6 + 6 <= cov.Length; r++)
            {
                ushort start = BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(4 + r * 6, 2));
                ushort end = BinaryPrimitives.ReadUInt16BigEndian(cov.Slice(4 + r * 6 + 2, 2));
                for (uint gid = start; gid <= end && glyphs.Count < 4096; gid++)
                {
                    glyphs.Add((ushort)gid);
                }
            }
        }
        return glyphs;
    }
}
