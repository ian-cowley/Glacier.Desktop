namespace Glacier.Desktop.Tests;

using System;
using Glacier.Desktop.Grids;
using Glacier.Desktop.Interop;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Plot.Figures;
using Xunit;

public sealed class InteractiveWidgetKitTests
{
    [Fact]
    public void TextBox_EditSelectionClipboardUndoRedo_WorksEndToEnd()
    {
        var clipboard = new InMemoryClipboard();
        var tb = new TextBox("Hello") { Clipboard = clipboard, Width = 240f, Height = 32f };
        tb.Measure(240f, 32f);
        tb.Arrange(new LayoutBox(240f, 32f, 0f, 0f));

        tb.OnTextInput(' ');
        tb.OnTextInput('W');
        tb.OnTextInput('o');
        tb.OnTextInput('r');
        tb.OnTextInput('l');
        tb.OnTextInput('d');
        Assert.Equal("Hello World", tb.Text);

        tb.OnKeyDown(0x41, InputModifiers.Control); // Ctrl+A
        Assert.Equal("Hello World", tb.SelectedText);

        tb.OnKeyDown(0x43, InputModifiers.Control); // Ctrl+C
        Assert.Equal("Hello World", clipboard.GetText());

        tb.OnKeyDown(0x5A, InputModifiers.Control); // Ctrl+Z
        Assert.Equal("Hello Worl", tb.Text);

        tb.OnKeyDown(0x59, InputModifiers.Control); // Ctrl+Y
        Assert.Equal("Hello World", tb.Text);

        tb.OnImeComposition("!", isCommit: true);
        Assert.Equal("Hello World!", tb.Text);
    }

    [Fact]
    public void CoreWidgets_CheckBoxRadioToggleSliderComboTreeTabScrollSplitDialog_FunctionCorrectly()
    {
        var popupHost = new PopupOverlayHost();

        var cb = new CheckBox("ThreeState") { IsThreeState = true };
        cb.Toggle(); Assert.True(cb.IsChecked);
        cb.Toggle(); Assert.Null(cb.IsChecked);
        cb.Toggle(); Assert.False(cb.IsChecked);

        var radioGroup = new FlexRow();
        var r1 = new RadioButton("A", "g1", isChecked: true);
        var r2 = new RadioButton("B", "g1", isChecked: false);
        radioGroup.Add(r1);
        radioGroup.Add(r2);
        r2.IsChecked = true;
        Assert.False(r1.IsChecked);

        var sw = new ToggleSwitch("GPU");
        sw.OnKeyDown(0x20, InputModifiers.None);
        Assert.True(sw.IsOn);

        var slider = new Slider(0, 100, 20) { TickFrequency = 10, Width = 200f, Height = 26f };
        slider.Arrange(new LayoutBox(200f, 26f, 0f, 0f));
        slider.OnPointerDown(150f, 13f, 0);
        Assert.True(slider.Value >= 60.0);

        var combo = new ComboBox { PopupHost = popupHost, Width = 180f, Height = 32f };
        combo.Items.Add("Direct3D 12");
        combo.Items.Add("Vulkan");
        combo.Arrange(new LayoutBox(180f, 32f, 0f, 0f));
        combo.ToggleOpen();
        Assert.True(popupHost.HasOverlays);
        combo.EnsureDropDown().Arrange(new LayoutBox(800f, 600f, 0f, 0f));
        combo.EnsureDropDown().OnPointerDown(20f, combo.EnsureDropDown().ActualY + 35f, 0);
        Assert.Equal(1, combo.SelectedIndex);
        Assert.False(popupHost.HasOverlays);

        var tree = new TreeView { Width = 240f, Height = 200f };
        var rootNode = new TreeNodeItem("Root", isExpanded: false);
        for (int i = 0; i < 1000; i++) rootNode.AddChild($"Leaf {i}");
        tree.Roots.Add(rootNode);
        tree.RefreshHierarchy();
        tree.Arrange(new LayoutBox(240f, 200f, 0f, 0f));
        Assert.Equal(1, tree.VisibleCount);
        tree.OnPointerDown(10f, 10f, 0); // Expand chevron
        Assert.Equal(1001, tree.VisibleCount);

        var tabs = new TabControl { Width = 400f, Height = 200f };
        tabs.AddTab("Tab 1", new TextBlock("One"), canClose: true);
        tabs.AddTab("Tab 2", new TextBlock("Two"), canClose: true);
        Assert.Equal(0, tabs.SelectedIndex);
        tabs.SelectedIndex = 1;
        Assert.Equal("Tab 2", tabs.SelectedTab!.Header);
        tabs.CloseTab(1);
        Assert.Single(tabs.Tabs);

        var scroll = new ScrollView { Width = 200f, Height = 100f };
        scroll.Content = new Panel { Width = 200f, Height = 500f };
        scroll.Measure(200f, 100f);
        scroll.Arrange(new LayoutBox(200f, 100f, 0f, 0f));
        scroll.OnPointerWheel(50f, 50f, -120f);
        Assert.True(scroll.ScrollOffsetY > 0f);

        var split = new SplitView { Width = 400f, Height = 200f, FirstPane = new Panel(), SecondPane = new Panel() };
        split.Measure(400f, 200f);
        split.Arrange(new LayoutBox(400f, 200f, 0f, 0f));
        split.OnPointerDown(split.FirstPane.ActualWidth + 2f, 50f, 0);
        split.OnPointerMove(300f, 50f, true);
        Assert.True(split.SplitRatio > 0.6f);

        var dialog = new DialogOverlay("Confirm", new TextBlock("Proceed?")) { OverlayHost = popupHost };
        popupHost.Show(dialog);
        dialog.OnKeyDown(0x1B, InputModifiers.None);
        Assert.False(dialog.DialogResult);
        Assert.False(popupHost.HasOverlays);
    }

    [Fact]
    public void VirtualDataGrid_SortColumnResizeHorizontalScrollAndClipboard_WorkCorrectly()
    {
        var df = PolarisGridBridge.CreateSyntheticBenchmarkFrame(100);
        var clipboard = new InMemoryClipboard();
        using var grid = new VirtualDataGrid
        {
            SourceDataFrame = df,
            Clipboard = clipboard,
            Width = 300f,
            Height = 200f
        };
        grid.Measure(300f, 200f);
        grid.Arrange(new LayoutBox(300f, 200f, 0f, 0f));

        grid.SortByColumn(0, descending: true);
        Assert.True(grid.SortDescending);
        grid.OnKeyDown(0x28, InputModifiers.None); // Select row 0 (which is ID=100 after desc sort)
        Assert.Equal(0L, grid.SelectedRowIndex);
        grid.OnKeyDown(0x43, InputModifiers.Control); // Ctrl+C
        Assert.StartsWith("100\t", clipboard.GetText());

        grid.SetColumnWidth(0, 400f);
        Assert.True(grid.MaxScrollOffsetX > 0f);
        grid.ScrollHorizontalBy(50f);
        Assert.Equal(50f, grid.ScrollOffsetX);
        grid.ClearSort();
        Assert.Equal(-1, grid.SortColumnIndex);
    }

    [Fact]
    public void PlotCanvas_DirtyTrackingAndRender_ProduceCleanOutput()
    {
        using var renderer = new HeadlessWindowRenderer(320, 200);
        var fig = new Figure { Title = "DirtyCheck" };
        fig.PlotSignal([1f, 2f, 3f, 4f], label: "S");
        using var canvas = new PlotCanvas(fig) { Width = 320f, Height = 200f, AutoRefresh = false };

        renderer.BeginFrame();
        renderer.RenderTree(canvas, 320f, 200f);
        renderer.EndFrame();
        Assert.Equal(1, renderer.RenderedFrameCount);

        canvas.InvalidatePlot();
        renderer.BeginFrame();
        renderer.RenderTree(canvas, 320f, 200f);
        renderer.EndFrame();
        Assert.Equal(2, renderer.RenderedFrameCount);
    }
}
