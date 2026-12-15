# Glacier.Desktop User Manual

This manual covers the retained-mode visual tree, Flexbox/Grid layout, OpenType text stack, interactive widgets, virtualized grids, plotting canvas, GPU swapchains, windowing/input, and audio HAL in `src/Glacier.Desktop` (`v2.0.1`, targeting `Glacier.Graphics 2.0.0`, `Glacier.Plot 2.0.0`, and `Glacier.Polaris`).

---

## 1. Visual Tree, Containers & Interactive Controls (`Glacier.Desktop.UI`)

Every element derives from `VisualNode` (`Measure`, `Arrange`, `Render`, `HitTest`) with dirty-state invalidation (`InvalidateMeasure`, `InvalidateArrange`, `InvalidateVisual`), `MinWidth`/`MaxWidth`, `ClipToBounds`, `Opacity`, `ZIndex`, `Focusable`, and routed pointer/keyboard/text events:

- **Containers (`Glacier.Desktop.UI.Containers`):**
  - `DockPanel` (`DockPosition.Top`, `Bottom`, `Left`, `Right`, `Fill`)
  - `FlexRow(spacing)` / `FlexColumn(spacing)` (backed by `LayoutStyle` for `FlexWrap`, `FlexGrow`, `FlexShrink`, `JustifyContent`, `AlignItems`)
  - `GridPanel` (`Px`/`Fr`/`Auto` row and column track definitions via `GridLayoutEngine`)
  - `Panel` (`BackgroundColor` using `Color4`)
  - `ScrollView` (horizontal and vertical scrolling viewport)
  - `SplitView` (resizable split panes)
- **Controls (`Glacier.Desktop.UI.Controls`):**
  - `MenuBar` / `MenuItem`, `StatusBar`, `DesktopButton`, `TextBlock`
  - `TextBox` (selection, caret blink, undo/redo, `IClipboard` copy/paste, IME composition)
  - `CheckBox` (2-state / 3-state), `RadioButton`, `ToggleSwitch`, `Slider`
  - `ComboBox`, `TreeView`, `TabControl`, `DialogOverlay`, `NativeFileDialog`
- **Overlays & Input Routing:**
  - `PopupOverlayHost` manages dropdown and modal overlays above the visual tree.
  - `UiInputRouter` centralizes pointer capture, hover state, focus/Tab traversal, and popup hit-testing across `GlacierWindow`.

---

## 2. Virtual DataGrid & Charts (`VirtualDataGrid`, `PlotCanvas`)

### Binding 1M+ Rows (`PolarisGridBridge`)

```csharp
using Glacier.Desktop.Grids;
using Glacier.Desktop.Interop;

var df = PolarisGridBridge.CreateSyntheticBenchmarkFrame(1_000_000);
var grid = new VirtualDataGrid
{
    SourceDataFrame = df,
    Width = 1200f,
    Height = 700f
};
```

`VirtualDataGrid` reads only the visible row window using `VirtualRowSpan` without cloning the backing `DataFrame` columns. It supports zero-copy index sort indirection, interactive column resizing, horizontal scrolling, keyboard navigation, clipboard copy, and nested mouse-wheel routing.

### Embedding `Glacier.Plot` (`2.0.0`) Figures

```csharp
var figure = new Figure { Title = "Latency" };
figure.PlotLine(df.Columns[0], df.Columns[1], label: "Signal");
var chart = new PlotCanvas(figure) { Height = 300f };
```

`PlotCanvas` tracks figure/size dirtiness and re-renders only when needed.

---

## 3. GPU Swapchains, Windowing, DPI & Input (`Glacier.Desktop.Windowing`)

- **`GlacierWindow(title, width, height)`:** Hosts `RootVisual`, processes OS input events and `UiInputRouter` dispatch, executes `Step(deltaTime)` (measure/arrange/render), and presents frames cleanly (`Dispose()` releases native window handles).
- **`IGpuSwapchain` & `SwapchainFactory`:**
  - `D3D12Swapchain`: Direct3D 12 + `IDXGISwapChain4` + DirectComposition (`Present1` dirty rects, `GetFrameLatencyWaitableObject`, `Srgb8` / `ScRgbFp16` / `Hdr10Bt2020`).
  - `VulkanSwapchain`: Vulkan WSI (`VkSurfaceKHR`, `VkDevice`, `VkSwapchainKHR`, `VK_EXT_hdr_metadata`).
  - `MetalSwapchain`: Apple `MTLCommandQueue` / `CAMetalDrawable` (throws `PlatformNotSupportedException` on non-Apple platforms).
  - `SoftwareSwapchain`: Headless and CPU fallback implementing `ISwapchain.CurrentBackBuffer`.
- **`GlacierGraphicsRenderer` & `HeadlessWindowRenderer`:** Share one `Glacier.Graphics 2.0.0` rendering pipeline supporting live swapchain presentation or offscreen headless software frames for tests and CI.
- **DPI & Clipboard:** `IDpiAwareWindow` and `DisplayScaleInfo` expose `PerMonitorV2` scale factors (`ToPhysicalPixels`, `ToLogicalDips`); `IClipboard` provides `Win32Clipboard` and `InMemoryClipboard`.
- **Input Polling (`Glacier.Desktop.Windowing.Input`):** `InputPoller`, `InputState`, `KeyboardState`, `MouseState`, `GamepadState`, and `IInputReceiver`.

---

## 4. Layout Engines & OpenType Text (`Glacier.Desktop.Layout`, `Glacier.Desktop.Text`)

- **Flex & Grid Solvers:** `FlexLayoutEngine` and `GridLayoutEngine` compute responsive layouts against `LayoutStyle` with `LayoutCache` (`0 B` steady-state cached allocations).
- **SIMD Row Kernels (`LayoutKernels`):**
  - `LayoutKernels.ArrangeHorizontalRow(Span<LayoutBox> boxes, float startX, float spacing)`
  - `LayoutKernels.ArrangeHorizontalRowSoA(ReadOnlySpan<float> desiredWidths, Span<float> actualXs, float startX, float spacing)` — separates widths from full `LayoutBox` structs so AVX-512 Kogge-Stone prefix scans achieve `3.18x` speedup over scalar on `10,000` elements.
- **OpenType Text Stack:** `FontCollection`, `OpenTypeShaper` (`kern`/`GPOS`/`GSUB`), and `TextLayout` provide span-based shaping, word wrapping, caret placement, and range hit-testing.

---

## 5. Audio HAL (`Glacier.Desktop.Audio`)

```csharp
using Glacier.Desktop.Audio;

using IAudioDevice device = AudioFactory.CreateDefaultDevice(sampleRate: 48000, channels: 2);
using IAudioStream stream = AudioFactory.CreateStream(sampleRate: 48000, channels: 2, bufferCapacity: 16384);
```

`AudioFactory` selects WASAPI on Windows, ALSA on Linux, or CoreAudio on macOS/iOS, falling back transparently to `SimulatedAudioDevice` (backed by lock-free `SpscAudioRingBuffer`) in headless environments.
