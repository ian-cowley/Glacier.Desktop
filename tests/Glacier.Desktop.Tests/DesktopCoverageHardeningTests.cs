namespace Glacier.Desktop.Tests;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Glacier.Desktop.Audio;
using Glacier.Desktop.Audio.Simulated;
using Glacier.Desktop.Audio.Wasapi;
using Glacier.Desktop.Grids;
using Glacier.Desktop.Interop;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Input;
using Glacier.Desktop.Windowing.Platform;
using Glacier.Desktop.Windowing.Platform.Headless;
using Glacier.Desktop.Windowing.Platform.Mobile;
using Glacier.Desktop.Windowing.Platform.Win32;
using Glacier.Desktop.Windowing.Swapchain;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Desktop.Windowing.Swapchain.Software;
using Glacier.Desktop.Windowing.Swapchain.Vulkan;
using Glacier.Graphics;
using Glacier.Plot.Figures;
using Glacier.Polaris;
using Glacier.Polaris.Data;
using Glacier.Polaris.Memory;
using Xunit;

public sealed class DesktopCoverageHardeningTests
{
    private sealed class CustomSeries<T> : Series<T> where T : unmanaged
    {
        public CustomSeries(string name, T[] values) : base(name, values.Length)
        {
            values.CopyTo(Memory.Span);
        }

        public override ISeries CloneEmpty(int length) => new CustomSeries<T>(Name, new T[length]);
    }

    [Fact]
    public void SimdLayout_CoversVector256TierAndSmallSizes()
    {
        // count=8 directly exercises the AVX2 Vector256 8-element Kogge-Stone tier even when AVX-512 is supported.
        foreach (int count in new[] { 0, 1, 3, 8, 24 })
        {
            var boxes = new LayoutBox[count];
            var widths = new float[count];
            var actualXs = new float[count];

            for (int i = 0; i < count; i++)
            {
                float w = 15f + i * 2f;
                boxes[i] = new LayoutBox(w, 20f);
                widths[i] = w;
            }

            LayoutKernels.ArrangeHorizontalRow(boxes, 5f, 3f);
            LayoutKernels.ArrangeHorizontalRowSoA(widths, actualXs, 5f, 3f);

            float expected = 5f;
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(expected, boxes[i].ActualX, 2);
                Assert.Equal(expected, actualXs[i], 2);
                expected += widths[i] + 3f;
            }
        }
    }

    [Fact]
    public void ContainersAndControls_DockLeftRight_PanelEnumeration_StatusBar_TextBlock_Color4()
    {
        var dock = new DockPanel();
        var left = new Panel { Width = 60f, Height = 100f };
        var right = new Panel { Width = 80f, Height = 100f };
        var hidden = new Panel { Width = 50f, Height = 50f, IsVisible = false };
        var status = new StatusBar("Idle");
        var fill = new Panel();

        Assert.Equal("Idle", status.Status);
        status.Status = "Running 120 FPS";
        Assert.Equal("Running 120 FPS", status.Status);

        dock.Add(left, DockPosition.Left);
        dock.Add(right, DockPosition.Right);
        dock.Add(hidden, DockPosition.Top);
        dock.Add(status, DockPosition.Bottom);
        dock.Add(fill, DockPosition.Fill);

        dock.Measure(800f, 600f);
        dock.Arrange(new LayoutBox(800f, 600f, 0f, 0f));

        Assert.Equal(0f, left.ActualX, 2);
        Assert.Equal(60f, left.Bounds.DesiredWidth, 2);
        Assert.Equal(720f, right.ActualX, 2);
        Assert.Equal(60f, fill.ActualX, 2);
        Assert.Equal(660f, fill.Bounds.DesiredWidth, 2);

        // Panel.Remove(non-child) and IEnumerable coverage
        var stray = new Panel();
        Assert.False(dock.Remove(stray));
        int enumCount = 0;
        foreach (VisualNode _ in (IEnumerable)dock)
        {
            enumCount++;
        }
        Assert.Equal(5, enumCount);

        // TextBlock null text coercion & Color4 conversions
        var tb = new TextBlock(null!);
        Assert.Equal(string.Empty, tb.Text);
        tb.Text = null!;
        Assert.Equal(string.Empty, tb.Text);
        tb.Text = "OK";
        Assert.Equal("OK", tb.Text);

        Rgba32 rgba = Color4.GlacierBlue;
        Color4 roundTrip = rgba;
        Assert.Equal(Color4.GlacierBlue, roundTrip);
    }

    [Fact]
    public void MenuBar_ToggleRenderAndHitTest_CoverAllBranches()
    {
        using var renderer = new HeadlessWindowRenderer(600, 400);
        var root = new DockPanel();
        var menuBar = new MenuBar();
        var fileMenu = menuBar.AddMenu("File");
        var editMenu = menuBar.AddMenu("Edit");
        bool openClicked = false;
        var openItem = fileMenu.Add("Open", () => openClicked = true, "Ctrl+O");
        fileMenu.AddSeparator();
        var hiddenItem = fileMenu.Add("Hidden");
        hiddenItem.IsVisible = false;
        editMenu.Add("Undo", null, "Ctrl+Z");

        root.Add(menuBar, DockPosition.Top);
        root.Measure(600f, 400f);
        root.Arrange(new LayoutBox(600f, 400f, 0f, 0f));

        // Open then toggle closed
        menuBar.ToggleMenu(fileMenu);
        Assert.Same(fileMenu, menuBar.OpenMenu);
        menuBar.ToggleMenu(fileMenu);
        Assert.Null(menuBar.OpenMenu);

        // Re-open and render dropdown with hovered item + separator
        menuBar.ToggleMenu(fileMenu);
        openItem.IsHovered = true;
        var drop = menuBar.ActiveDropDown!;
        Assert.Same(fileMenu, drop.Owner);
        drop.UpdateLayout();

        // HitTest on item, separator, empty margin inside dropdown, and outside dropdown
        var hitOpen = drop.HitTest(openItem.Bounds.ActualX + 10f, openItem.Bounds.ActualY + 5f);
        Assert.Same(openItem, hitOpen);

        // Separator Measure + PerformClick is a no-op; normal item invokes callback and closes menu
        var sep = fileMenu.Items[1];
        sep.Measure(200f, 50f);
        Assert.Equal(8f, sep.Bounds.DesiredHeight);
        var hitSep = drop.HitTest(sep.Bounds.ActualX + 10f, sep.Bounds.ActualY + 2f);
        Assert.Same(drop, hitSep);

        Assert.Null(drop.HitTest(drop.Bounds.ActualX + drop.Bounds.DesiredWidth + 50f, drop.Bounds.ActualY));

        renderer.BeginFrame();
        renderer.RenderTree(root, 600f, 400f);
        drop.Render(renderer.Canvas);
        renderer.EndFrame();

        // Separator PerformClick is a no-op; normal item invokes callback and closes menu
        sep.PerformClick();
        Assert.Same(fileMenu, menuBar.OpenMenu);
        openItem.PerformClick();
        Assert.True(openClicked);
        Assert.Null(menuBar.OpenMenu);
    }

    [Fact]
    public void VirtualDataGrid_AllSeriesTypes_ScrollbarDrag_Selection_AndGuards()
    {
        using var renderer = new HeadlessWindowRenderer(900, 400);

        var intCol = new Int32Series("Int", 4);
        intCol[0] = 42;
        intCol[1] = 2048; // uncached >= 1024
        intCol[2] = -7;   // negative
        intCol.ValidityMask.SetNull(3);

        var floatCol = new Float32Series("Flt", 4);
        floatCol[0] = 1.5f;

        var dblCol = new Float64Series("Dbl", 4);
        dblCol[0] = 3.14159;

        var longCol = new Int64Series("Lng", 4);
        longCol[0] = 9_000_000_000L;

        var catCol = CategoricalSeries.FromStrings("Cat", ["One", "Two", "One", "Two"]);
        catCol.Memory.Span[2] = 999u; // out-of-range code -> "Unknown"

        string longStr = new string('x', 300); // > 256 triggers ArrayPool rent in RenderCell
        var utf8Col = new Utf8StringSeries("Str", ["Hi", string.Empty, longStr, "End"]);

        var u32Col = new UInt32Series("U32", 4);
        u32Col[0] = 10u;
        var u64Col = new UInt64Series("U64", 4);
        u64Col[0] = 20ul;
        var boolCol = new BooleanSeries("Bit", [true, false, true, false]);
        var i8Col = new Int8Series("I8", 4);
        i8Col[0] = -5;
        var u8Col = new UInt8Series("U8", 4);
        u8Col[0] = 250;
        var i16Col = new Int16Series("I16", 4);
        i16Col[0] = -300;
        var u16Col = new UInt16Series("U16", 4);
        u16Col[0] = 60000;

        var decCol = new CustomSeries<decimal>("Dec", [12.34m, 0m, 0m, 0m]);
        var dtCol = new CustomSeries<DateTime>("Dt", [new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), default, default, default]);
        var dtoCol = new CustomSeries<DateTimeOffset>("Dto", [new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), default, default, default]);
        var tsCol = new CustomSeries<TimeSpan>("Ts", [TimeSpan.FromSeconds(42), default, default, default]);
        var objCol = new ObjectSeries("Obj", ["FallbackText", "A", 123, "Z"]);

        var df = new DataFrame([
            intCol, floatCol, dblCol, longCol, catCol, utf8Col,
            u32Col, u64Col, boolCol, i8Col, u8Col, i16Col, u16Col,
            decCol, dtCol, dtoCol, tsCol, objCol
        ]);

        var span = new VirtualRowSpan(1L, 32f, 28f);
        Assert.Equal(1L, span.RowIndex);
        Assert.Equal(32f, span.ScreenY);
        Assert.Equal(28f, span.Height);

        var grid = new VirtualDataGrid
        {
            SourceDataFrame = df,
            Width = 900f,
            Height = 100f, // Small viewport to guarantee scrollable range
            HeaderHeight = 30f,
            RowHeight = 25f
        };
        Assert.Same(df, grid.SourceDataFrame);

        grid.Measure(900f, 100f);
        grid.Arrange(new LayoutBox(900f, 100f, 0f, 0f));

        // Select row 1
        Assert.True(grid.HandleMouseDown(100f, 60f));
        Assert.Equal(1L, grid.SelectedRowIndex);

        // Scrollbar drag
        Assert.True(grid.HandleMouseDown(895f, 90f));
        Assert.True(grid.HandleMouseMove(895f, 70f, isMouseDown: true));
        Assert.False(grid.HandleMouseMove(895f, 70f, isMouseDown: false));

        renderer.BeginFrame();
        renderer.RenderTree(grid, 900f, 100f);
        renderer.EndFrame();

        grid.HandleMouseUp();
        Assert.False(grid.HandleMouseDown(-10f, -10f));

        // Empty DataFrame + IsVisible=false + null SourceDataFrame
        grid.SourceDataFrame = new DataFrame([new Int32Series("Empty", 0)]);
        grid.ScrollToRow(0);
        renderer.BeginFrame();
        renderer.RenderTree(grid, 900f, 100f);
        renderer.EndFrame();

        grid.IsVisible = false;
        renderer.BeginFrame();
        renderer.RenderTree(grid, 900f, 100f);
        renderer.EndFrame();

        grid.SourceDataFrame = null;
        Assert.False(grid.HandleMouseDown(10f, 50f));

        grid.Dispose();
        grid.Dispose();
        Assert.False(grid.HandleMouseDown(10f, 50f));
        Assert.Throws<ObjectDisposedException>(() => grid.Render(renderer.Canvas));
    }

    [Fact]
    public void Renderers_PlotCanvas_And_GlacierWindow_LifecycleAndGuards()
    {
        var desc = new SwapchainDescription(64, 64, BufferCount: 2);
        var ownedSw = new SoftwareSwapchain(desc);
        var renderer = new GlacierGraphicsRenderer(64, 64, ownedSw, ownsSwapchain: true);
        Assert.NotNull(renderer.Framebuffer);
        Assert.NotNull(renderer.Canvas);
        Assert.Same(ownedSw, renderer.Swapchain);
        renderer.Dispose();
        renderer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => renderer.BeginFrame());
        Assert.Throws<ObjectDisposedException>(() => renderer.RenderTree(new Panel(), 64, 64));
        Assert.Throws<ObjectDisposedException>(() => renderer.EndFrame());
        Assert.Throws<ObjectDisposedException>(() => renderer.EncodeToPng());
        Assert.Throws<ObjectDisposedException>(() => _ = ownedSw.CurrentBackBuffer);

        using var headlessRenderer = new HeadlessWindowRenderer(120, 80);
        Assert.Equal(120, headlessRenderer.Width);
        Assert.Equal(80, headlessRenderer.Height);
        Assert.NotNull(headlessRenderer.Framebuffer);
        Assert.NotNull(headlessRenderer.Canvas);

        var fig = new Figure();
        fig.PlotSignal(new float[] { 1f, 2f, 3f }, label: "S");
        var plot = new PlotCanvas(fig) { Width = 100f, Height = 60f };
        plot.Measure(120f, 80f);
        plot.Arrange(new LayoutBox(120f, 80f, 0f, 0f));
        headlessRenderer.BeginFrame();
        plot.Render(headlessRenderer.Canvas);
        plot.Width = 110f; // Resize path
        plot.Measure(120f, 80f);
        plot.Render(headlessRenderer.Canvas);
        plot.IsVisible = false;
        plot.Render(headlessRenderer.Canvas);
        headlessRenderer.EndFrame();

        plot.Dispose();
        plot.Dispose();
        Assert.Throws<ObjectDisposedException>(() => plot.Render(headlessRenderer.Canvas));

        // GlacierWindow with HeadlessWindow: Resized, Closing, VirtualDataGrid mouse down, no-grid wheel
        using var nativeWin = new HeadlessWindow(new WindowOptions { Width = 400, Height = 300 });
        using var gw = new GlacierWindow("Test", 400, 300, nativeWindow: nativeWin);
        using var sc = nativeWin.CreateSwapchain(new SwapchainDescription(400, 300));
        Assert.IsType<SoftwareSwapchain>(sc);

        bool closed = false;
        gw.Closed += () => closed = true;
        gw.Show();

        var grid = new VirtualDataGrid
        {
            SourceDataFrame = PolarisGridBridge.CreateSyntheticBenchmarkFrame(100),
            Width = 400f,
            Height = 300f
        };
        var container = new Panel();
        container.Add(grid);
        gw.RootVisual = container;
        gw.RenderFrame();

        nativeWin.Size = new WindowSize(500, 350);
        Assert.Equal(500, gw.Width);
        Assert.Equal(350, gw.Height);

        nativeWin.EnqueueInput(new InputEvent(InputEventType.MouseDown, 0, 100f, 40f, 1000UL));
        gw.PollEvents();
        Assert.Equal(0L, grid.SelectedRowIndex);

        // MouseWheel when no grid exists under RootVisual
        gw.RootVisual = new Panel();
        nativeWin.EnqueueInput(new InputEvent(InputEventType.MouseWheel, 0, 50f, -120f, 2000UL));
        gw.PollEvents();

        nativeWin.TriggerClosing();
        Assert.True(closed);

        // PollEvents / RenderFrame guards when closed or without native window
        using var standaloneWin = new GlacierWindow("Standalone", 200, 200);
        standaloneWin.PollEvents();
        standaloneWin.RenderFrame();
    }

    [Fact]
    public void InputState_KeyboardState_MouseState_CoverAllBranchesAndBounds()
    {
        var input = new InputState();
        input.OnInput(new InputEvent(InputEventType.TouchStart, 0, 42f, 84f, 100UL));
        Assert.True(input.Mouse.LeftButton);
        Assert.Equal(42f, input.Mouse.X);

        input.OnInput(new InputEvent(InputEventType.TouchMove, 0, 50f, 90f, 200UL));
        Assert.True(input.Mouse.LeftButton);
        Assert.Equal(50f, input.Mouse.X);

        input.OnInput(new InputEvent(InputEventType.TouchEnd, 0, 50f, 90f, 300UL));
        Assert.False(input.Mouse.LeftButton);

        var kb = new KeyboardState();
        kb.SetKey(-1, true);
        kb.SetKey(256, true);
        Assert.False(kb.IsKeyDown(-1));
        Assert.False(kb.IsKeyDown(256));

        foreach (int vk in new[] { 10, 70, 140, 210 })
        {
            kb.SetKey(vk, true);
            Assert.True(kb.IsKeyDown(vk));
            kb.SetKey(vk, false);
            Assert.False(kb.IsKeyDown(vk));
        }

        var mouse = new MouseState();
        mouse.SetButton(5, true); // out of range ignored
        Assert.False(mouse.IsButtonDown(-1));
        Assert.False(mouse.IsButtonDown(5));

        mouse.SetButton(2, true);
        mouse.SetButton(3, true);
        mouse.SetButton(4, true);
        Assert.True(mouse.MiddleButton);
        Assert.True(mouse.XButton1);
        Assert.True(mouse.XButton2);
        Assert.True(mouse.IsButtonDown(2));
        Assert.True(mouse.IsButtonDown(3));
        Assert.True(mouse.IsButtonDown(4));

        mouse.SetButton(2, false);
        mouse.SetButton(3, false);
        mouse.SetButton(4, false);
        Assert.False(mouse.MiddleButton);
        Assert.False(mouse.XButton1);
        Assert.False(mouse.XButton2);
    }

    [Fact]
    public void AudioRingBuffer_SimulatedAudio_And_WasapiGuards()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpscAudioRingBuffer(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpscAudioRingBuffer(-8));

        var rb = new SpscAudioRingBuffer(64);
        Assert.True(rb.TryWrite(ReadOnlySpan<float>.Empty));
        Assert.Equal(0, rb.Write(ReadOnlySpan<float>.Empty));
        Assert.Equal(0, rb.Read(Span<float>.Empty));

        using var sim = new SimulatedAudioDevice(48000, 2, 64);
        Assert.Equal(64, sim.AvailableWrite);
        Assert.True(sim.Write(new float[64]));
        Assert.False(sim.Write(new float[16])); // triggers underrun/overflow count
        Assert.Equal(1, sim.UnderrunCount);

        sim.Dispose();
        sim.Dispose();
        Assert.Throws<ObjectDisposedException>(() => sim.Play(new float[4]));
        Assert.Throws<ObjectDisposedException>(() => sim.Drain(4));
        Assert.Throws<ObjectDisposedException>(() => sim.SetMasterVolume(0.5f));
        Assert.Throws<ObjectDisposedException>(() => sim.Start());

        if (OperatingSystem.IsWindows())
        {
            bool hasEndpoint = WasapiInterop.TryAcquireDefaultRenderEndpoint(out IntPtr dev);
            if (hasEndpoint && dev != IntPtr.Zero)
            {
                Marshal.Release(dev);
                using var stream = new WasapiAudioStream(48000, 2, 1024);
                Assert.Equal(1024, stream.BufferCapacity);
                Assert.Equal(1024, stream.AvailableWrite);
                stream.Volume = 0.0f;
                Assert.Equal(0.0f, stream.Volume);
                stream.Start();
                stream.Start(); // idempotent start
                stream.Write(new float[512]);
                System.Threading.Thread.Sleep(45);
                stream.Write(new float[256]);
                System.Threading.Thread.Sleep(25);
                stream.Stop();
                stream.Dispose();
                stream.Dispose();
                Assert.Throws<ObjectDisposedException>(() => stream.Write(new float[4]));
                Assert.Throws<ObjectDisposedException>(() => stream.Start());
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => new WasapiAudioStream(48000, 2, 256));
            }
        }
    }

    [Fact]
    public void MobileHalWindows_And_SwapchainFactory_CoverGuardsAndBackends()
    {
        Assert.Throws<ArgumentNullException>(() => SwapchainFactory.Create(null!, new SwapchainDescription(64, 64)));
        Assert.Throws<ArgumentException>(() => new SoftwareSwapchain(new SwapchainDescription(0, 64)));

        using var sw = new SoftwareSwapchain(new SwapchainDescription(32, 32, 2));
        Assert.Equal(2, sw.BufferCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => sw.Resize(0, 32));
        sw.Dispose();
        sw.Dispose();
        Assert.Throws<ObjectDisposedException>(() => sw.Present());
        Assert.Throws<ObjectDisposedException>(() => sw.Resize(16, 16));

        using var android = new AndroidNativeWindow(new WindowOptions { Title = "Droid", Width = 100, Height = 200, IsVisible = false });
        android.Title = "Droid2";
        Assert.Equal("Droid2", android.Title);
        android.IsVisible = true;
        Assert.True(android.IsVisible);
        Assert.Equal(100, android.Size.Width);
        bool androidResized = false;
        android.Resized += (_, _) => androidResized = true;
        android.Size = new WindowSize(100, 200); // no-op same size
        Assert.False(androidResized);
        android.Size = new WindowSize(120, 240);
        Assert.True(androidResized);
        android.PollEvents();
        android.AttachSurface(IntPtr.Zero);
        using (var asc = android.CreateSwapchain(new SwapchainDescription(120, 240)))
        {
            Assert.IsType<SoftwareSwapchain>(asc);
        }
        android.Dispose();
        android.Dispose();
        Assert.Throws<ObjectDisposedException>(() => android.AttachSurface(IntPtr.Zero));
        Assert.Throws<ObjectDisposedException>(() => android.CreateSwapchain(new SwapchainDescription(120, 240)));

        using var ios = new IosUiWindow(new WindowOptions { Title = "iOS", Width = 100, Height = 200, IsVisible = false });
        ios.Title = "iOS2";
        Assert.Equal("iOS2", ios.Title);
        ios.IsVisible = true;
        Assert.True(ios.IsVisible);
        Assert.Equal(100, ios.Size.Width);
        bool iosResized = false;
        ios.Resized += (_, _) => iosResized = true;
        ios.Size = new WindowSize(100, 200);
        Assert.False(iosResized);
        ios.Size = new WindowSize(150, 300);
        Assert.True(iosResized);
        ios.PollEvents();
        ios.AttachHandles(IntPtr.Zero, IntPtr.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(() => ios.SetPreferredFramesPerSecond(0));
        using (var isc = ios.CreateSwapchain(new SwapchainDescription(150, 300)))
        {
            Assert.IsType<SoftwareSwapchain>(isc);
        }
        ios.Dispose();
        ios.Dispose();
        Assert.Throws<ObjectDisposedException>(() => ios.AttachHandles(IntPtr.Zero, IntPtr.Zero));
        Assert.Throws<ObjectDisposedException>(() => ios.CreateSwapchain(new SwapchainDescription(150, 300)));

        Assert.Throws<ArgumentException>(() => new VulkanSwapchain(IntPtr.Zero, new SwapchainDescription(64, 64)));
        if (VulkanSwapchain.IsSupported)
        {
            Assert.Throws<ArgumentException>(() => new VulkanSwapchain(new IntPtr(1), new SwapchainDescription(0, 64)));
        }

        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS())
        {
            Assert.Throws<PlatformNotSupportedException>(() => SwapchainFactory.Create(android, new SwapchainDescription(64, 64), SwapchainBackend.Metal));
        }

        using var swFromFactory = SwapchainFactory.Create(android, new SwapchainDescription(64, 64), SwapchainBackend.Software);
        Assert.IsType<SoftwareSwapchain>(swFromFactory);
    }

    [Fact]
    public unsafe void Win32Window_HiddenMessageLoop_And_SwapchainIntegration_WorkOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;

        // Rgba->Bgra argument guards
        Assert.Throws<ArgumentException>(() => Win32Window.ConvertRgbaToBgra(new byte[3], new byte[4]));
        Assert.Throws<ArgumentException>(() => Win32Window.ConvertRgbaToBgra(new byte[8], new byte[4]));

        var dock = new DockPanel();
        var menuBar = new MenuBar();
        var fileMenu = menuBar.AddMenu("File");
        bool menuClicked = false;
        var openItem = fileMenu.Add("Open", () => menuClicked = true, "Ctrl+O");
        fileMenu.AddSeparator();
        var editMenu = menuBar.AddMenu("Edit");
        editMenu.Add("Copy");

        bool btnClicked = false;
        var button = new DesktopButton("Action", () => btnClicked = true) { Width = 120f, Height = 32f };
        var grid = new VirtualDataGrid
        {
            SourceDataFrame = PolarisGridBridge.CreateSyntheticBenchmarkFrame(50),
            RowHeight = 24f,
            HeaderHeight = 30f
        };

        dock.Add(menuBar, DockPosition.Top);
        dock.Add(button, DockPosition.Top);
        dock.Add(grid, DockPosition.Fill);

        // Exercise 4-arg constructor (immediately hide) & GlacierDesktopWindowFactory.CreateManagedWindow
        using (var fourArg = new Win32Window("FourArgProbe", 160, 120, new Panel()))
        {
            fourArg.IsVisible = false;
        }
        using (var managed = GlacierDesktopWindowFactory.CreateManagedWindow("ManagedProbe", 160, 120))
        {
            managed.IsVisible = false;
        }

        // Exercise EnableRawInput = false Win32Window so all non-raw-input WM_* dispatch paths are covered
        using (var nonRawWin = new Win32Window(new WindowOptions
        {
            Title = "NonRawHidden",
            Width = 360,
            Height = 280,
            IsVisible = false,
            EnableRawInput = false,
            DarkMode = false
        }))
        {
            Assert.False(nonRawWin.IsVisible);
            Assert.Equal(360, nonRawWin.Size.Width);
            var nonRawEvents = new List<InputEvent>();
            nonRawWin.InputReceived += e => nonRawEvents.Add(e);

            var nrDock = new DockPanel();
            var nrMenuBar = new MenuBar();
            var nrFile = nrMenuBar.AddMenu("File");
            nrFile.Add("New");
            var nrEdit = nrMenuBar.AddMenu("Edit");
            nrEdit.Add("Paste");
            var nrBtn = new DesktopButton("Btn") { Width = 100f, Height = 30f };
            nrDock.Add(nrMenuBar, DockPosition.Top);
            nrDock.Add(nrBtn, DockPosition.Top);
            nonRawWin.RootVisual = nrDock;
            nonRawWin.RenderFrame();

            IntPtr nrHwnd = nonRawWin.NativeHandle;
            IntPtr MakeNrLParam(int x, int y) => (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

            // Hover button first so WM_SETCURSOR hits hand cursor branch, then hover top menu, then outside
            User32.PostMessageW(nrHwnd, User32.WM_MOUSEMOVE, IntPtr.Zero, MakeNrLParam((int)(nrBtn.Bounds.ActualX + 8), (int)(nrBtn.Bounds.ActualY + 8)));
            nonRawWin.PollEvents();
            User32.PostMessageW(nrHwnd, User32.WM_SETCURSOR, IntPtr.Zero, IntPtr.Zero);
            User32.PostMessageW(nrHwnd, User32.WM_MOUSEMOVE, IntPtr.Zero, MakeNrLParam((int)(nrFile.Bounds.ActualX + 8), (int)(nrFile.Bounds.ActualY + 8)));
            User32.PostMessageW(nrHwnd, User32.WM_LBUTTONDOWN, IntPtr.Zero, MakeNrLParam((int)(nrFile.Bounds.ActualX + 8), (int)(nrFile.Bounds.ActualY + 8)));
            nonRawWin.PollEvents();

            // Hover second top-level menu item while first popup is open, click first top-level menu item while popup open, then click outside popup
            User32.PostMessageW(nrHwnd, User32.WM_MOUSEMOVE, IntPtr.Zero, MakeNrLParam((int)(nrEdit.Bounds.ActualX + 8), (int)(nrEdit.Bounds.ActualY + 8)));
            nonRawWin.PollEvents();
            User32.PostMessageW(nrHwnd, User32.WM_LBUTTONDOWN, IntPtr.Zero, MakeNrLParam((int)(nrFile.Bounds.ActualX + 8), (int)(nrFile.Bounds.ActualY + 8)));
            User32.PostMessageW(nrHwnd, User32.WM_LBUTTONUP, IntPtr.Zero, MakeNrLParam((int)(nrFile.Bounds.ActualX + 8), (int)(nrFile.Bounds.ActualY + 8)));
            nonRawWin.PollEvents();
            User32.PostMessageW(nrHwnd, User32.WM_LBUTTONDOWN, IntPtr.Zero, MakeNrLParam(250, 250));
            User32.PostMessageW(nrHwnd, User32.WM_LBUTTONUP, IntPtr.Zero, MakeNrLParam(250, 250));
            User32.PostMessageW(nrHwnd, User32.WM_KEYDOWN, (IntPtr)0x42, IntPtr.Zero);
            User32.PostMessageW(nrHwnd, User32.WM_KEYUP, (IntPtr)0x42, IntPtr.Zero);
            User32.PostMessageW(nrHwnd, User32.WM_RBUTTONDOWN, IntPtr.Zero, MakeNrLParam(10, 10));
            User32.PostMessageW(nrHwnd, User32.WM_RBUTTONUP, IntPtr.Zero, MakeNrLParam(10, 10));
            User32.PostMessageW(nrHwnd, User32.WM_MBUTTONDOWN, IntPtr.Zero, MakeNrLParam(10, 10));
            User32.PostMessageW(nrHwnd, User32.WM_MBUTTONUP, IntPtr.Zero, MakeNrLParam(10, 10));
            User32.PostMessageW(nrHwnd, User32.WM_XBUTTONDOWN, (IntPtr)(1 << 16), MakeNrLParam(10, 10));
            User32.PostMessageW(nrHwnd, User32.WM_XBUTTONUP, (IntPtr)(2 << 16), MakeNrLParam(10, 10));
            User32.PostMessageW(nrHwnd, User32.WM_MOUSEWHEEL, (IntPtr)(120 << 16), MakeNrLParam(10, 10));

            // WM_DPICHANGED with valid RECT pointer
            IntPtr pRect = Marshal.AllocHGlobal(Marshal.SizeOf<User32.RECT>());
            try
            {
                Marshal.StructureToPtr(new User32.RECT { left = 100, top = 100, right = 480, bottom = 380 }, pRect, false);
                User32.PostMessageW(nrHwnd, User32.WM_DPICHANGED, IntPtr.Zero, pRect);
                nonRawWin.PollEvents();
            }
            finally
            {
                Marshal.FreeHGlobal(pRect);
            }

            Assert.True(nonRawEvents.Count >= 10);

            // Explicit Direct3D12 + Vulkan SwapchainFactory routes
            using (var d3dFactorySc = SwapchainFactory.Create(nonRawWin, new SwapchainDescription(64, 64), SwapchainBackend.Direct3D12))
            {
                Assert.IsType<D3D12Swapchain>(d3dFactorySc);
            }

            if (VulkanSwapchain.IsSupported)
            {
                try
                {
                    using var vkSc = SwapchainFactory.Create(nonRawWin, new SwapchainDescription(64, 64), SwapchainBackend.Vulkan);
                    if (vkSc is VulkanSwapchain vks)
                    {
                        vks.Resize(96, 96);
                        Assert.Throws<ArgumentOutOfRangeException>(() => vks.Resize(0, 96));
                        vks.Dispose();
                        vks.Dispose();
                    }
                }
                catch (InvalidOperationException)
                {
                    // No Vulkan ICD installed on runner
                }
            }
        }

        // Cross-thread Dispose branch on Win32Window (use Thread to avoid xUnit1031)
        var crossThreadWin = new Win32Window(new WindowOptions { Width = 120, Height = 100, IsVisible = false, EnableRawInput = false });
        var disposeThread = new System.Threading.Thread(() => crossThreadWin.Dispose());
        disposeThread.Start();
        disposeThread.Join();

        // Win32RawInput null/zero guards
        Win32RawInput.Process(IntPtr.Zero, IntPtr.Zero, null, 0UL);
        Win32RawInput.Process(IntPtr.Zero, IntPtr.Zero, _ => { }, 0UL);

        // Exercise GlacierDesktopWindowFactory.CreateManagedWindow briefly (hidden immediately)
        using (var managed = GlacierDesktopWindowFactory.CreateManagedWindow("ManagedProbe", 160, 120))
        {
            managed.IsVisible = false;
        }

        using var win = new Win32Window(new WindowOptions
        {
            Title = "HiddenWin32Test",
            Width = 480,
            Height = 360,
            IsVisible = false,
            Resizable = false,
            DarkMode = true,
            EnableRawInput = true,
            PerMonitorDpiAware = true
        });
        win.RootVisual = dock;
        win.SetTitle("UpdatedWin32");
        Assert.Equal("UpdatedWin32", win.Title);
        win.Size = new WindowSize(500, 380);
        Assert.Equal(500, win.Width);
        Assert.Equal(380, win.Height);

        bool keyCbHit = false;
        bool wheelCbHit = false;
        bool mouseCbHit = false;
        win.KeyDownCallback = _ => keyCbHit = true;
        win.ScrollCallback = _ => wheelCbHit = true;
        win.MouseDownCallback = (_, _) => mouseCbHit = true;

        win.RenderFrame();

        // D3D12 HDR + non-waitable + SoftwareSwapchain bound to Win32Window
        Assert.True(D3D12Swapchain.IsSupported);
        using (var hdrD3D = new D3D12Swapchain(win.NativeHandle, new SwapchainDescription(64, 64, BufferCount: 2, EnableHdr: true, LowLatencyWaitable: false)))
        {
            Assert.True(hdrD3D.IsHdrEnabled);
            Assert.True(hdrD3D.IsHardwareDeviceAvailable);
            _ = hdrD3D.IsTearingSupported;
            hdrD3D.Present(vsync: true);
            Assert.Throws<ArgumentOutOfRangeException>(() => hdrD3D.Resize(0, 64));
        }

        using (var autoSc = win.CreateSwapchain(new SwapchainDescription(64, 64)))
        {
            Assert.NotNull(autoSc);
        }

        using (var swSc = SwapchainFactory.Create(win, new SwapchainDescription(64, 64), SwapchainBackend.Software))
        {
            swSc.Present(vsync: true);
            swSc.Present(vsync: false);
        }

        // Dispatch Win32 messages through PollEvents
        IntPtr hwnd = win.NativeHandle;
        IntPtr MakeLParam(int x, int y) => (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

        User32.PostMessageW(hwnd, User32.WM_ERASEBKGND, IntPtr.Zero, IntPtr.Zero);
        User32.PostMessageW(hwnd, User32.WM_PAINT, IntPtr.Zero, IntPtr.Zero);
        User32.PostMessageW(hwnd, User32.WM_SETCURSOR, IntPtr.Zero, IntPtr.Zero);
        User32.PostMessageW(hwnd, User32.WM_SIZE, IntPtr.Zero, MakeLParam(500, 380));
        User32.PostMessageW(hwnd, User32.WM_KEYDOWN, (IntPtr)0x41, IntPtr.Zero); // 'A'
        User32.PostMessageW(hwnd, User32.WM_KEYUP, (IntPtr)0x41, IntPtr.Zero);
        User32.PostMessageW(hwnd, User32.WM_RBUTTONDOWN, IntPtr.Zero, MakeLParam(200, 200));
        User32.PostMessageW(hwnd, User32.WM_RBUTTONUP, IntPtr.Zero, MakeLParam(200, 200));
        User32.PostMessageW(hwnd, User32.WM_MBUTTONDOWN, IntPtr.Zero, MakeLParam(200, 200));
        User32.PostMessageW(hwnd, User32.WM_MBUTTONUP, IntPtr.Zero, MakeLParam(200, 200));
        User32.PostMessageW(hwnd, User32.WM_XBUTTONDOWN, (IntPtr)(1 << 16), MakeLParam(200, 200));
        User32.PostMessageW(hwnd, User32.WM_XBUTTONUP, (IntPtr)(2 << 16), MakeLParam(200, 200));
        User32.PostMessageW(hwnd, User32.WM_MOUSEWHEEL, (IntPtr)(120 << 16), MakeLParam(200, 200));

        // Open menu, hover dropdown item, click dropdown item, then hover & click button, then drag grid
        menuBar.ToggleMenu(fileMenu);
        fileMenu.DropDown!.UpdateLayout();
        int dropX = (int)(openItem.Bounds.ActualX + 8);
        int dropY = (int)(openItem.Bounds.ActualY + 8);
        User32.PostMessageW(hwnd, User32.WM_MOUSEMOVE, IntPtr.Zero, MakeLParam(dropX, dropY));
        User32.PostMessageW(hwnd, User32.WM_LBUTTONDOWN, IntPtr.Zero, MakeLParam(dropX, dropY));
        User32.PostMessageW(hwnd, User32.WM_LBUTTONUP, IntPtr.Zero, MakeLParam(dropX, dropY));
        win.PollEvents();

        int btnX = (int)(button.Bounds.ActualX + 10);
        int btnY = (int)(button.Bounds.ActualY + 10);
        User32.PostMessageW(hwnd, User32.WM_MOUSEMOVE, IntPtr.Zero, MakeLParam(btnX, btnY));
        User32.PostMessageW(hwnd, User32.WM_LBUTTONDOWN, IntPtr.Zero, MakeLParam(btnX, btnY));
        User32.PostMessageW(hwnd, User32.WM_LBUTTONUP, IntPtr.Zero, MakeLParam(btnX, btnY));
        win.PollEvents();

        // Click grid scrollbar and drag
        int sbX = (int)(grid.Bounds.ActualX + grid.Bounds.DesiredWidth - 4);
        int sbY = (int)(grid.Bounds.ActualY + grid.HeaderHeight + 20);
        User32.PostMessageW(hwnd, User32.WM_LBUTTONDOWN, IntPtr.Zero, MakeLParam(sbX, sbY));
        User32.PostMessageW(hwnd, User32.WM_MOUSEMOVE, IntPtr.Zero, MakeLParam(sbX, sbY + 40));
        User32.PostMessageW(hwnd, User32.WM_LBUTTONUP, IntPtr.Zero, MakeLParam(sbX, sbY + 40));
        win.PollEvents();

        // Escape closes open popup
        menuBar.ToggleMenu(editMenu);
        User32.PostMessageW(hwnd, User32.WM_KEYDOWN, (IntPtr)0x1B, IntPtr.Zero);
        win.PollEvents();
        Assert.Null(menuBar.OpenMenu);

        Assert.True(keyCbHit);
        Assert.True(wheelCbHit);
        Assert.True(mouseCbHit);
        Assert.True(menuClicked);
        Assert.True(btnClicked);

        // Single-iteration RunLoop exit via Close()
        int steps = 0;
        win.RunLoop(_ =>
        {
            steps++;
            win.Close();
        });
        Assert.Equal(1, steps);

        User32.PostMessageW(hwnd, User32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        win.PollEvents();
    }
}
