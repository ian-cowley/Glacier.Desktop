namespace Glacier.Desktop.UI.Containers;

using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;

/// <summary>
/// Ergonomic CSS Grid layout container backed by <see cref="GridLayoutEngine"/>.
/// </summary>
public class GridPanel : Panel
{
    public GridPanel(float columnGap = 8f, float rowGap = 8f)
    {
        LayoutStyle.Display = DisplayMode.Grid;
        LayoutStyle.ColumnGap = columnGap;
        LayoutStyle.RowGap = rowGap;
    }

    public GridTrack[]? Columns
    {
        get => LayoutStyle.GridTemplateColumns;
        set { LayoutStyle.GridTemplateColumns = value; InvalidateMeasure(); }
    }

    public GridTrack[]? Rows
    {
        get => LayoutStyle.GridTemplateRows;
        set { LayoutStyle.GridTemplateRows = value; InvalidateMeasure(); }
    }

    public void Add(VisualNode child, int row, int column, int rowSpan = 1, int columnSpan = 1)
    {
        child.LayoutStyle.GridRow = row;
        child.LayoutStyle.GridColumn = column;
        child.LayoutStyle.GridRowSpan = rowSpan;
        child.LayoutStyle.GridColumnSpan = columnSpan;
        base.Add(child);
    }
}
