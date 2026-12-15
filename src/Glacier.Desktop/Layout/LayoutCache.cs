namespace Glacier.Desktop.Layout;

using System;

/// <summary>
/// 4-slot Taffy-style per-node measurement and layout cache preventing exponential re-measurement
/// in deeply nested Flex and Grid trees.
/// </summary>
public sealed class LayoutCache
{
    private struct CacheEntry
    {
        public bool Valid;
        public float AvailableWidth;
        public float AvailableHeight;
        public float MeasuredWidth;
        public float MeasuredHeight;
    }

    private readonly CacheEntry[] _entries = new CacheEntry[4];
    private int _nextSlot;

    public bool TryGetMeasure(float availableWidth, float availableHeight, out float measuredWidth, out float measuredHeight)
    {
        for (int i = 0; i < _entries.Length; i++)
        {
            ref readonly var e = ref _entries[i];
            if (e.Valid &&
                MathF.Abs(e.AvailableWidth - availableWidth) < 1e-3f &&
                MathF.Abs(e.AvailableHeight - availableHeight) < 1e-3f)
            {
                measuredWidth = e.MeasuredWidth;
                measuredHeight = e.MeasuredHeight;
                return true;
            }
        }

        measuredWidth = 0f;
        measuredHeight = 0f;
        return false;
    }

    public void StoreMeasure(float availableWidth, float availableHeight, float measuredWidth, float measuredHeight)
    {
        _entries[_nextSlot] = new CacheEntry
        {
            Valid = true,
            AvailableWidth = availableWidth,
            AvailableHeight = availableHeight,
            MeasuredWidth = measuredWidth,
            MeasuredHeight = measuredHeight
        };
        _nextSlot = (_nextSlot + 1) & 3;
    }

    public void Invalidate()
    {
        for (int i = 0; i < _entries.Length; i++)
        {
            _entries[i].Valid = false;
        }
    }
}
