namespace Glacier.Desktop.Layout;

using System;

public enum DisplayMode : byte
{
    Auto = 0,
    Flex = 1,
    Grid = 2,
    Block = 3,
    None = 4
}

public enum FlexDirection : byte
{
    Row = 0,
    Column = 1,
    RowReverse = 2,
    ColumnReverse = 3
}

public enum FlexWrap : byte
{
    NoWrap = 0,
    Wrap = 1,
    WrapReverse = 2
}

public enum JustifyContent : byte
{
    FlexStart = 0,
    FlexEnd = 1,
    Center = 2,
    SpaceBetween = 3,
    SpaceAround = 4,
    SpaceEvenly = 5
}

public enum AlignItems : byte
{
    Stretch = 0,
    FlexStart = 1,
    FlexEnd = 2,
    Center = 3
}

public enum AlignSelf : byte
{
    Auto = 0,
    Stretch = 1,
    FlexStart = 2,
    FlexEnd = 3,
    Center = 4
}

public enum AlignContent : byte
{
    Stretch = 0,
    FlexStart = 1,
    FlexEnd = 2,
    Center = 3,
    SpaceBetween = 4,
    SpaceAround = 5
}

public enum GridTrackKind : byte
{
    Auto = 0,
    Px = 1,
    Fr = 2,
    MinMax = 3
}

/// <summary>
/// CSS Grid track sizing specification (<c>px</c>, <c>fr</c>, <c>auto</c>, or <c>minmax(minPx, maxPx)</c>).
/// </summary>
public readonly record struct GridTrack(GridTrackKind Kind, float Value = 0f, float MaxValue = float.PositiveInfinity)
{
    public static readonly GridTrack Auto = new(GridTrackKind.Auto);
    public static GridTrack Px(float pixels) => new(GridTrackKind.Px, MathF.Max(0f, pixels));
    public static GridTrack Fr(float fraction = 1f) => new(GridTrackKind.Fr, MathF.Max(0f, fraction));
    public static GridTrack MinMax(float minPx, float maxPx) => new(GridTrackKind.MinMax, MathF.Max(0f, minPx), MathF.Max(minPx, maxPx));
}

/// <summary>
/// Taffy-compatible Flexbox and CSS Grid layout style properties attached to <see cref="UI.VisualNode"/>.
/// </summary>
public sealed class LayoutStyle
{
    public DisplayMode Display { get; set; } = DisplayMode.Auto;
    public FlexDirection FlexDirection { get; set; } = FlexDirection.Row;
    public FlexWrap FlexWrap { get; set; } = FlexWrap.NoWrap;
    public JustifyContent JustifyContent { get; set; } = JustifyContent.FlexStart;
    public AlignItems AlignItems { get; set; } = AlignItems.Stretch;
    public AlignSelf AlignSelf { get; set; } = AlignSelf.Auto;
    public AlignContent AlignContent { get; set; } = AlignContent.Stretch;

    public float FlexGrow { get; set; } = 0f;
    public float FlexShrink { get; set; } = 1f;
    public float FlexBasis { get; set; } = float.NaN;

    public float RowGap { get; set; } = 0f;
    public float ColumnGap { get; set; } = 0f;

    public float AspectRatio { get; set; } = float.NaN;

    public GridTrack[]? GridTemplateColumns { get; set; }
    public GridTrack[]? GridTemplateRows { get; set; }
    public int GridColumn { get; set; } = -1; // -1 = auto placement
    public int GridRow { get; set; } = -1;
    public int GridColumnSpan { get; set; } = 1;
    public int GridRowSpan { get; set; } = 1;
}
