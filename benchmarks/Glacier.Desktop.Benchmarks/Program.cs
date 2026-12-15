namespace Glacier.Desktop.Benchmarks;

using System;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Glacier.Desktop.Grids;
using Glacier.Desktop.Interop;
using Glacier.Desktop.Layout;
using Glacier.Desktop.Text;
using Glacier.Desktop.UI;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform.Win32;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Polaris;
using Glacier.Graphics;
using Glacier.Graphics.Raster;

public class Program
{
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--standalone")
        {
            RunStandaloneBenchmark();
            return;
        }

        BenchmarkRunner.Run<DesktopBenchmarks>();
    }

    private static void RunStandaloneBenchmark()
    {
        Console.WriteLine("===============================================================================");
        Console.WriteLine("  GLACIER.DESKTOP SIMD KOGGE-STONE LAYOUT BENCHMARK (10,000 BOXES)");
        Console.WriteLine("===============================================================================\n");

        const int boxCount = 10000;
        const int iterations = 50000;
        var boxes = new LayoutBox[boxCount];
        var scalarBoxes = new LayoutBox[boxCount];
        var soaWidths = new float[boxCount];
        var soaActualXs = new float[boxCount];

        for (int i = 0; i < boxCount; i++)
        {
            boxes[i] = new LayoutBox(60f + (i % 50), 28f, 0f, 0f);
            scalarBoxes[i] = boxes[i];
            soaWidths[i] = boxes[i].DesiredWidth;
        }

        // Warmup
        for (int w = 0; w < 500; w++)
        {
            LayoutKernels.ArrangeHorizontalRow(boxes.AsSpan(), 0f, 5f);
            LayoutKernels.ArrangeHorizontalRowSoA(soaWidths.AsSpan(), soaActualXs.AsSpan(), 0f, 5f);
        }

        // 1. Scalar Baseline
        var swScalar = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < iterations; it++)
        {
            float curX = 0f;
            for (int i = 0; i < boxCount; i++)
            {
                scalarBoxes[i].ActualX = curX;
                curX += scalarBoxes[i].DesiredWidth + 5f;
            }
        }
        swScalar.Stop();
        double scalarUs = (swScalar.Elapsed.TotalMicroseconds) / iterations;
        double scalarOps = (boxCount * (double)iterations) / swScalar.Elapsed.TotalSeconds;

        // 2. AVX-512 AoS
        var swAos = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < iterations; it++)
        {
            LayoutKernels.ArrangeHorizontalRow(boxes.AsSpan(), 0f, 5f);
        }
        swAos.Stop();
        double aosUs = (swAos.Elapsed.TotalMicroseconds) / iterations;
        double aosOps = (boxCount * (double)iterations) / swAos.Elapsed.TotalSeconds;

        // 3. AVX-512 SoA
        var swSoa = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < iterations; it++)
        {
            LayoutKernels.ArrangeHorizontalRowSoA(soaWidths.AsSpan(), soaActualXs.AsSpan(), 0f, 5f);
        }
        swSoa.Stop();
        double soaUs = (swSoa.Elapsed.TotalMicroseconds) / iterations;
        double soaOps = (boxCount * (double)iterations) / swSoa.Elapsed.TotalSeconds;

        Console.WriteLine($"Scalar Baseline: {scalarUs:F3} μs / 10k boxes ({scalarOps / 1e6:F2} M boxes/sec)");
        Console.WriteLine($"AVX-512 AoS:     {aosUs:F3} μs / 10k boxes ({aosOps / 1e6:F2} M boxes/sec) - {scalarUs / aosUs:F2}x vs Scalar");
        Console.WriteLine($"AVX-512 SoA:     {soaUs:F3} μs / 10k boxes ({soaOps / 1e6:F2} M boxes/sec) - {scalarUs / soaUs:F2}x vs Scalar, {aosUs / soaUs:F2}x vs AoS");

        // 4. VirtualDataGrid (1M rows) & Full Visual Tree Render
        var bench = new DesktopBenchmarks();
        bench.Setup();
        try
        {
            for (int w = 0; w < 50; w++) bench.Benchmark_VirtualGrid_Render();
            const int gridFrames = 500;
            var swGrid = System.Diagnostics.Stopwatch.StartNew();
            for (int f = 0; f < gridFrames; f++) bench.Benchmark_VirtualGrid_Render();
            swGrid.Stop();
            double gridMs = swGrid.Elapsed.TotalMilliseconds / gridFrames;
            Console.WriteLine($"VirtualDataGrid (1M rows, 1280x800): {gridMs:F3} ms/frame ({gridFrames / swGrid.Elapsed.TotalSeconds:F1} FPS)");

            for (int w = 0; w < 50; w++) bench.Benchmark_VisualTree_Frame();
            const int treeFrames = 500;
            var swTree = System.Diagnostics.Stopwatch.StartNew();
            for (int f = 0; f < treeFrames; f++) bench.Benchmark_VisualTree_Frame();
            swTree.Stop();
            double treeMs = swTree.Elapsed.TotalMilliseconds / treeFrames;
            Console.WriteLine($"Full Visual Tree Step (1280x800):    {treeMs:F3} ms/frame ({treeFrames / swTree.Elapsed.TotalSeconds:F1} FPS)");

            // 5. v2.0.0: FlexLayoutEngine 1,000-node Wrap/Grow (cold solver + cached)
            var flexRoot = new FlexRow(spacing: 4f) { Width = 1200f, Height = 900f };
            flexRoot.LayoutStyle.FlexWrap = FlexWrap.Wrap;
            flexRoot.LayoutStyle.RowGap = 4f;
            for (int i = 0; i < 1000; i++)
            {
                var item = new Panel { Width = 40f + (i % 5) * 10f, Height = 24f };
                item.LayoutStyle.FlexGrow = (i % 3) + 1;
                flexRoot.Add(item);
            }
            for (int w = 0; w < 20; w++)
            {
                flexRoot.Measure(1200f + (w & 1), 900f);
                flexRoot.Arrange(new LayoutBox(1200f + (w & 1), 900f, 0f, 0f));
            }
            const int flexIters = 2000;
            var swFlexCold = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < flexIters; i++)
            {
                float w = 1200f + (i & 1);
                flexRoot.Measure(w, 900f);
                flexRoot.Arrange(new LayoutBox(w, 900f, 0f, 0f));
            }
            swFlexCold.Stop();
            double flexColdUs = swFlexCold.Elapsed.TotalMicroseconds / flexIters;

            flexRoot.Measure(1200f, 900f);
            flexRoot.Arrange(new LayoutBox(1200f, 900f, 0f, 0f));
            long cachedBytesBefore = GC.GetAllocatedBytesForCurrentThread();
            long cachedT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < flexIters; i++)
            {
                flexRoot.Measure(1200f, 900f);
                flexRoot.Arrange(new LayoutBox(1200f, 900f, 0f, 0f));
            }
            double cachedElapsedSec = System.Diagnostics.Stopwatch.GetElapsedTime(cachedT0).TotalMicroseconds;
            long cachedBytes = GC.GetAllocatedBytesForCurrentThread() - cachedBytesBefore;
            double flexCachedUs = cachedElapsedSec / flexIters;
            Console.WriteLine($"FlexLayout (1,000 nodes wrap+grow):  {flexColdUs:F2} μs/solve | Cached: {flexCachedUs:F2} μs ({cachedBytes} B alloc)");

            // 6. v2.0.0: OpenTypeShaper + TextLayout Wrap
            FontCollection.Default.TryGetFace("Sans-Serif", bold: false, out var otFace, out var otBytes);
            Span<ShapedGlyph> glyphs = stackalloc ShapedGlyph[256];
            ReadOnlySpan<char> sampleText = "Glacier.Desktop v2.0.0 Native AOT OpenType shaper AV fi office kerning & word-wrap benchmark line.".AsSpan();
            var textLayout = new TextLayout();
            for (int w = 0; w < 50; w++)
            {
                OpenTypeShaper.Shared.Shape(sampleText, otFace, otBytes, 14f, glyphs);
                textLayout.Build(sampleText.ToString(), 14f, "Sans-Serif", bold: false, maxWidth: 260f, wrap: true);
            }
            const int textIters = 5000;
            var swShape = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < textIters; i++)
            {
                OpenTypeShaper.Shared.Shape(sampleText, otFace, otBytes, 14f, glyphs);
            }
            swShape.Stop();
            double shapeUs = swShape.Elapsed.TotalMicroseconds / textIters;

            string textStr = sampleText.ToString();
            var swWrap = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < textIters; i++)
            {
                textLayout.Build(textStr, 14f, "Sans-Serif", bold: false, maxWidth: 260f, wrap: true);
            }
            swWrap.Stop();
            double wrapUs = swWrap.Elapsed.TotalMicroseconds / textIters;
            Console.WriteLine($"OpenTypeShaper (94 chars):           {shapeUs:F2} μs/shape | TextLayout Wrap (260px): {wrapUs:F2} μs/build");

            // 7. v2.0.0: Real D3D12Swapchain 1920x1080 Present + DirectComposition Dirty-Rect PresentNativeTarget
            if (OperatingSystem.IsWindows())
            {
                using (var hwndWin = new Win32Window(new WindowOptions { Title = "BenchD3D12", Width = 1920, Height = 1080, IsVisible = false, EnableRawInput = false }))
                using (var d3d12 = new D3D12Swapchain(hwndWin.NativeHandle, new SwapchainDescription(1920, 1080, BufferCount: 3, EnableHdr: false, LowLatencyWaitable: true)))
                {
                    for (int w = 0; w < 10; w++) d3d12.Present(vsync: false);
                    const int d3dFrames = 200;
                    var swD3d = System.Diagnostics.Stopwatch.StartNew();
                    for (int f = 0; f < d3dFrames; f++) d3d12.Present(vsync: false);
                    swD3d.Stop();
                    double d3dMs = swD3d.Elapsed.TotalMilliseconds / d3dFrames;
                    Console.WriteLine($"D3D12Swapchain 1080p Present(0):     {d3dMs:F3} ms/frame ({d3dFrames / swD3d.Elapsed.TotalSeconds:F1} FPS)");
                }

                using (var dcompWin = new Win32Window(new WindowOptions { Title = "BenchDComp", Width = 1920, Height = 1080, IsVisible = false, EnableRawInput = false, UseDirectComposition = true }))
                using (var dcompSc = new D3D12Swapchain(dcompWin.NativeHandle, new SwapchainDescription(1920, 1080, BufferCount: 2, EnableHdr: false, LowLatencyWaitable: true, UseDirectComposition: true)))
                {
                    dcompSc.AcquireNativeTarget(out _);
                    dcompSc.PresentNativeTarget(vsync: false); // initial flip
                    Span<RectI> dirty = stackalloc RectI[1];
                    dirty[0] = new RectI(32, 32, 256, 64);
                    for (int w = 0; w < 10; w++)
                    {
                        dcompSc.AcquireNativeTarget(out _);
                        dcompSc.PresentNativeTarget(vsync: false, dirtyRects: dirty);
                    }
                    const int dcompFrames = 200;
                    var swDcomp = System.Diagnostics.Stopwatch.StartNew();
                    for (int f = 0; f < dcompFrames; f++)
                    {
                        dcompSc.AcquireNativeTarget(out _);
                        dcompSc.PresentNativeTarget(vsync: false, dirtyRects: dirty);
                    }
                    swDcomp.Stop();
                    double dcompMs = swDcomp.Elapsed.TotalMilliseconds / dcompFrames;
                    Console.WriteLine($"D3D12 DComp 1080p Dirty Present1:    {dcompMs:F3} ms/frame ({dcompFrames / swDcomp.Elapsed.TotalSeconds:F1} FPS)");
                }
            }
        }
        finally
        {
            bench.Cleanup();
        }
    }
}

[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 3)]
public class DesktopBenchmarks
{
    private const int BoxCount = 10000;
    private LayoutBox[] _boxes = null!;
    private LayoutBox[] _scalarBoxes = null!;
    private float[] _soaWidths = null!;
    private float[] _soaActualXs = null!;

    private DataFrame _polarisFrame = null!;
    private VirtualDataGrid _dataGrid = null!;
    private LinearFramebuffer _framebuffer = null!;
    private CpuGraphicsCanvas _canvas = null!;

    private GlacierWindow _window = null!;

    [GlobalSetup]
    public void Setup()
    {
        _boxes = new LayoutBox[BoxCount];
        _scalarBoxes = new LayoutBox[BoxCount];
        _soaWidths = new float[BoxCount];
        _soaActualXs = new float[BoxCount];
        for (int i = 0; i < BoxCount; i++)
        {
            _boxes[i] = new LayoutBox(60f + (i % 50), 28f, 0f, 0f);
            _scalarBoxes[i] = _boxes[i];
            _soaWidths[i] = _boxes[i].DesiredWidth;
        }

        _polarisFrame = PolarisGridBridge.CreateSyntheticBenchmarkFrame(1_000_000);
        _dataGrid = new VirtualDataGrid
        {
            SourceDataFrame = _polarisFrame,
            Width = 1200f,
            Height = 700f
        };
        _dataGrid.Measure(1200f, 700f);
        _dataGrid.Arrange(new LayoutBox(1200f, 700f, 0f, 0f));

        _framebuffer = new LinearFramebuffer(1280, 800);
        _canvas = new CpuGraphicsCanvas(_framebuffer);

        // Visual tree layout with menus, panels, buttons, and status bar
        var dock = new DockPanel();
        var menu = new MenuBar();
        menu.Add(new MenuItem("File"));
        menu.Add(new MenuItem("Edit"));
        menu.Add(new MenuItem("View"));
        menu.Add(new MenuItem("Help"));
        dock.Add(menu, DockPosition.Top);

        var statusBar = new StatusBar("Ready - 1,000,000 Records Loaded");
        dock.Add(statusBar, DockPosition.Bottom);

        var row = new FlexRow(spacing: 8f);
        for (int i = 0; i < 20; i++)
        {
            row.Add(new DesktopButton($"Action {i + 1}") { Width = 90f, Height = 30f });
        }
        dock.Add(row, DockPosition.Top);

        var centralPanel = new Panel { BackgroundColor = Color4.DarkBackground };
        dock.Add(centralPanel, DockPosition.Fill);

        _window = new GlacierWindow("Benchmark Window", 1280, 800)
        {
            RootVisual = dock
        };
        _window.Show();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _canvas.Dispose();
        _framebuffer.Dispose();
        _window.Dispose();
    }

    [Benchmark(Description = "AVX-512/AVX2 Kogge-Stone Row Arrange (10,000 Boxes)")]
    public void Benchmark_KoggeStone_SIMD()
    {
        LayoutKernels.ArrangeHorizontalRow(_boxes.AsSpan(), 0f, 5f);
    }

    [Benchmark(Description = "AVX-512/AVX2 Kogge-Stone SoA Row Arrange (10,000 Boxes)")]
    public void Benchmark_KoggeStone_SoA()
    {
        LayoutKernels.ArrangeHorizontalRowSoA(_soaWidths.AsSpan(), _soaActualXs.AsSpan(), 0f, 5f);
    }

    [Benchmark(Baseline = true, Description = "Scalar Row Arrange Baseline (10,000 Boxes)")]
    public void Benchmark_ScalarRowArrange()
    {
        float curX = 0f;
        for (int i = 0; i < _scalarBoxes.Length; i++)
        {
            _scalarBoxes[i].ActualX = curX;
            curX += _scalarBoxes[i].DesiredWidth + 5f;
        }
    }

    [Benchmark(Description = "VirtualDataGrid 1M Row Viewport Slicing & Glacier.Graphics Render")]
    public void Benchmark_VirtualGrid_Render()
    {
        _dataGrid.ScrollOffsetY += 28f;
        if (_dataGrid.ScrollOffsetY > 28000f) _dataGrid.ScrollOffsetY = 0f;
        _dataGrid.Render(_canvas);
    }

    [Benchmark(Description = "Full Desktop Visual Tree Measure, Arrange, and Frame Render")]
    public void Benchmark_VisualTree_Frame()
    {
        _window.Step(0.016f);
    }
}
