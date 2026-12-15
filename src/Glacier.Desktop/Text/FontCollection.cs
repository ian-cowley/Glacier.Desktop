namespace Glacier.Desktop.Text;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Glacier.Graphics.Text;

/// <summary>
/// Thread-safe system font collection and fallback chain backed by <see cref="TrueTypeFont"/>.
/// </summary>
public sealed class FontCollection
{
    public static FontCollection Default { get; } = new();

    private readonly ConcurrentDictionary<string, (TrueTypeFont Face, byte[] RawBytes)> _faces = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _fallbackChain = new();
    private bool _discovered;
    private readonly object _initLock = new();

    public void EnsureDiscovered()
    {
        if (_discovered) return;
        lock (_initLock)
        {
            if (_discovered) return;

            RegisterCandidate("Sans-Serif", [
                @"C:\Windows\Fonts\segoeui.ttf",
                @"C:\Windows\Fonts\arial.ttf",
                @"C:\Windows\Fonts\calibri.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
                "/System/Library/Fonts/Helvetica.ttc"
            ]);
            RegisterCandidate("Sans-Serif-Bold", [
                @"C:\Windows\Fonts\segoeuib.ttf",
                @"C:\Windows\Fonts\arialbd.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"
            ]);
            RegisterCandidate("Monospace", [
                @"C:\Windows\Fonts\consola.ttf",
                @"C:\Windows\Fonts\lucon.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationMono-Regular.ttf",
                "/System/Library/Fonts/Menlo.ttc"
            ]);
            RegisterCandidate("Fallback", [
                @"C:\Windows\Fonts\seguisym.ttf",
                @"C:\Windows\Fonts\msgothic.ttc",
                @"C:\Windows\Fonts\malgun.ttf",
                "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf"
            ]);

            _discovered = true;
        }
    }

    private void RegisterCandidate(string logicalName, ReadOnlySpan<string> paths)
    {
        for (int i = 0; i < paths.Length; i++)
        {
            string p = paths[i];
            if (!File.Exists(p)) continue;
            try
            {
                byte[] bytes = File.ReadAllBytes(p);
                // TTC collections begin with 'ttcf'; TrueTypeFont parses SFNT single-font headers
                if (bytes.Length >= 12 && bytes[0] == (byte)'t' && bytes[1] == (byte)'t' && bytes[2] == (byte)'c' && bytes[3] == (byte)'f')
                {
                    continue;
                }
                var face = new TrueTypeFont(bytes);
                _faces[logicalName] = (face, bytes);
                _fallbackChain.Add(logicalName);
                return;
            }
            catch
            {
                // Try next font candidate
            }
        }
    }

    public bool TryGetFace(string familyName, bool bold, out TrueTypeFont? face, out byte[]? rawBytes)
    {
        EnsureDiscovered();
        string key = bold && string.Equals(familyName, "Sans-Serif", StringComparison.OrdinalIgnoreCase)
            ? "Sans-Serif-Bold"
            : familyName;

        if (_faces.TryGetValue(key, out var entry) || _faces.TryGetValue("Sans-Serif", out entry))
        {
            face = entry.Face;
            rawBytes = entry.RawBytes;
            return true;
        }

        face = null;
        rawBytes = null;
        return false;
    }

    public TrueTypeFont? ResolveGlyphFace(int codePoint, string preferredFamily, bool bold, out byte[]? rawBytes)
    {
        if (TryGetFace(preferredFamily, bold, out var primary, out rawBytes) && primary != null)
        {
            if (primary.GetGlyphIndex(codePoint) != 0)
            {
                return primary;
            }
        }

        for (int i = 0; i < _fallbackChain.Count; i++)
        {
            if (_faces.TryGetValue(_fallbackChain[i], out var fb) && fb.Face.GetGlyphIndex(codePoint) != 0)
            {
                rawBytes = fb.RawBytes;
                return fb.Face;
            }
        }

        rawBytes = null;
        return primary;
    }
}
