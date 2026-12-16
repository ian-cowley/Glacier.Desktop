# Tutorial: v2.0.0 Architecture Deep Dive

`Glacier.Desktop` v2 replaces GDI `StretchDIBits` blitting with native swapchains, CSS Flexbox/Grid solvers, pure C# OpenType shaping, and zero-allocation widget hot paths.

```mermaid
%%{init: {'theme': 'base', 'themeVariables': {
  'background': '#0f1014',
  'primaryColor': '#181a20',
  'primaryTextColor': '#e5e7eb',
  'primaryBorderColor': '#06b6d4',
  'lineColor': '#8b93a3',
  'secondaryColor': '#131419',
  'tertiaryColor': '#1e2028',
  'fontFamily': 'Inter, Segoe UI, sans-serif'
}}}%%
flowchart LR
    Input["Win32 / X11 / Wayland / Headless"] --> Router["UiInputRouter + Imm32 Caret"]
    Router --> Tree["VisualNode (VisualDirtyFlags)"]
    Tree --> Layout["FlexLayoutEngine / GridLayoutEngine + LayoutKernels"]
    Text["OpenTypeShaper + TextLayout"] --> Tree
    Layout --> Renderer["GlacierGraphicsRenderer"]
    Renderer -->|CurrentBackBuffer| CpuPath["Software / Upload Staging"]
    Renderer -->|AcquireNativeTarget| GpuPath["IGpuSwapchain (D3D12 / Vulkan / Metal)"]
```

## 1. Dual-Path `IGpuSwapchain`: D3D12 and Vulkan

`ISwapchain` keeps `CurrentBackBuffer` alive for CPU rasterizers like `GlacierGraphicsRenderer`. `IGpuSwapchain` adds `NativeDevice`, `NativeQueue`, `ColorSpace`, `PixelFormat`, `DpiScale`, `AcquireNativeTarget`, and `PresentNativeTarget`.

| Backend | Native Handles | Presentation Model | Platform Rule |
| :--- | :--- | :--- | :--- |
| `D3D12Swapchain` | `ID3D12Device*`, `ID3D12CommandQueue*`, `IDXGISwapChain4*` | `FLIP_SEQUENTIAL` (DirectComposition) or `FLIP_DISCARD` | Windows only; throws `PlatformNotSupportedException` elsewhere |
| `VulkanSwapchain` | `VkDevice`, `VkQueue`, `VkSwapchainKHR` | `MAILBOX`, `IMMEDIATE`, or `FIFO` WSI | Cross-platform where a Vulkan ICD loads |
| `MetalSwapchain` | `MTLDevice`, `MTLCommandQueue`, `CAMetalLayer` | `CAMetalDrawable` presentation | Apple platforms only; no CPU spoofing |
| `SoftwareSwapchain` | 64-byte aligned RGBA native buffers | CPU buffer rotation / headless CI | Always available |

`D3D12Swapchain` exposes two sharp edges worth respecting. First, DXGI Flip-Model requires one full-frame present after creation or `Resize` before `Present1` accepts dirty `RectI` regions. Second, `D3D12_TEXTURE_COPY_LOCATION` demands 256-byte row alignment, so non-aligned window widths copy tightly packed staging rows into an upload heap.

```csharp
using System;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform;
using Glacier.Desktop.Windowing.Swapchain;

var options = new WindowOptions
{
    Title = "Swapchain Probe",
    Width = 1280,
    Height = 800,
    UseDirectComposition = true,
    PreferredBackend = SwapchainBackend.Auto
};

using IWindow window = WindowFactory.CreateWindow(options);
var desc = new SwapchainDescription(1280, 800, BufferCount: 3, UseDirectComposition: true);
using ISwapchain swapchain = SwapchainFactory.Create(window, desc, SwapchainBackend.Auto);

if (swapchain is IGpuSwapchain gpu && gpu.AcquireNativeTarget(out SwapchainNativeTarget target))
{
    // Record GPU work against target.ResourceHandle and target.ViewOrLayoutHandle.
    // First flip after Resize must cover the full frame.
    gpu.PresentNativeTarget(vsync: true);

    if (gpu.AcquireNativeTarget(out _))
    {
        Span<RectI> dirty = [new RectI(0, 0, 256, 64)];
        gpu.PresentNativeTarget(vsync: true, dirtyRects: dirty);
    }
}
```

Pass `SwapchainBackend.Auto` when headless fallback to `SoftwareSwapchain` is acceptable, and read `SwapchainFactory.LastFallbackReason` when GPU init misses. Pass `SwapchainBackend.Direct3D12` or `SwapchainBackend.Vulkan` when a missing GPU driver should fail loudly instead of hiding behind CPU memory.

## 2. Flex, Grid, and SIMD Prefix Scans

`Panel` dispatches to `FlexLayoutEngine` or `GridLayoutEngine` based on `LayoutStyle.Display`. Both solvers read a 4-slot `LayoutCache` on `VisualNode`, returning cached bounds in `0 B` when `AvailableWidth` and `AvailableHeight` repeat unchanged.

```csharp
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI.Containers;

var shell = new GridPanel(columnGap: 8f, rowGap: 8f)
{
    Width = 960f,
    Height = 540f,
    Columns = [GridTrack.Px(220f), GridTrack.Fr(1f), GridTrack.MinMax(200f, 420f)],
    Rows = [GridTrack.Px(44f), GridTrack.Fr(1f)]
};

var toolbar = new FlexRow(spacing: 8f);
toolbar.LayoutStyle.JustifyContent = JustifyContent.SpaceBetween;
toolbar.LayoutStyle.FlexWrap = FlexWrap.Wrap;

var sidebar = new Panel();
var workspace = new Panel();

shell.Add(toolbar, row: 0, column: 0, rowSpan: 1, columnSpan: 3);
shell.Add(sidebar, row: 1, column: 0);
shell.Add(workspace, row: 1, column: 1, rowSpan: 1, columnSpan: 2);
```

Uniform 1D `FlexRow` and `FlexColumn` containers skip the multi-pass Flexbox solver when no item sets `FlexGrow`, `FlexBasis`, or `FlexWrap.Wrap`. They extract widths into a contiguous `Span<float>` and call `LayoutKernels.ArrangeHorizontalRowSoA`. That structure-of-arrays scan runs 16-wide AVX-512F and 8-wide AVX2 Kogge-Stone prefix sums without dragging `LayoutBox` structs through vector shuffle lanes.

## 3. OpenType Shaping and Win32 IME

`FontCollection.Default` locates system SFNT fonts once and caches `TrueTypeFont` faces alongside their raw file bytes. `OpenTypeShaper.Shared.Shape` parses `kern`, `GPOS`, and `GSUB` ligature tables into a static cache, then writes `ShapedGlyph` structs into caller-owned spans. Every glyph keeps its UTF-16 `ClusterIndex` and `CodeUnitLength`, which stops caret placement from drifting across ligatures and surrogate pairs.

```csharp
using System;
using Glacier.Desktop.Text;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Graphics;

FontCollection.Default.TryGetFace("Sans-Serif", bold: false, out var face, out var bytes);

Span<ShapedGlyph> glyphs = stackalloc ShapedGlyph[64];
int count = OpenTypeShaper.Shared.Shape("AV fi office".AsSpan(), face, bytes, 16f, glyphs);

var layout = new TextLayout();
layout.Build("AV fi office telemetry", 14f, "Sans-Serif", bold: false, maxWidth: 160f, wrap: true);
TextHitResult hit = layout.HitTestPoint(42f, 10f);

Span<RectF> selRects = stackalloc RectF[8];
int rectCount = layout.HitTestRange(0, hit.TextIndex, selRects);

var box = new TextBox { Clipboard = new InMemoryClipboard(), Width = 240f, Height = 32f };
box.OnImeComposition("ka", isCommit: false);
var caret = box.GetCaretScreenRect(); // Win32Window feeds this to ImmSetCompositionWindow
box.OnImeComposition("漢", isCommit: true);
```

On Windows, `Win32Window` handles `WM_IME_STARTCOMPOSITION` and reads `InputRouter.FocusedNode?.GetCaretScreenRect()`. It passes those coordinates to `Imm32.ImmSetCompositionWindow`, anchoring the OS candidate popup beneath the caret instead of the top-left corner of your monitor. `WM_IME_COMPOSITION` streams preview strings via `OnImeComposition(..., isCommit: false)` until `GCS_RESULTSTR` commits the final text.

## 4. Zero-Allocation Widgets and Steady-State Probes

Allocating `new Font(...)` or `new VectorPath()` inside `Render` turns a quiet 120 FPS desktop loop into a Gen-0 garbage factory. v2 controls pull cached fonts from `FontCache.Get(...)` and mutate private `VectorPath` fields (`Clear()` + `AddRoundedRect(...)`) reused across frames. `VisualNode` tracks four dirty bits (`Measure`, `Arrange`, `Visual`, `Subtree`) so idle frames sleep in `MsgWaitForMultipleObjectsEx` instead of burning CPU cycles repainting identical pixels.

Measure hot paths directly in `Release` mode after a short JIT warmup:

```csharp
using System;
using Glacier.Desktop.Layout;
using Glacier.Desktop.UI.Containers;
using Xunit;

var row = new FlexRow(spacing: 6f) { Width = 640f, Height = 40f };
for (int i = 0; i < 8; i++)
{
    var child = new Panel { Width = 40f, Height = 24f };
    child.LayoutStyle.FlexGrow = 1f;
    row.Add(child);
}

for (int w = 0; w < 5; w++)
{
    row.Measure(640f, 40f);
    row.Arrange(new LayoutBox(640f, 40f, 0f, 0f));
}

long before = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < 100; i++)
{
    row.Measure(640f, 40f);
    row.Arrange(new LayoutBox(640f, 40f, 0f, 0f));
}
Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
```

Run the offscreen visual regression and allocation suite without GPU hardware gates using:

```powershell
dotnet test Glacier.Desktop.slnx -c Release -p:NuGetAudit=false --filter "Hardware!=Gpu"
```

To run hardware GPU tests on a workstation with display drivers installed, drop the `--filter` flag. Keep `[Trait("Hardware", "Gpu")]` on every test that opens a real adapter.
