# Glacier.Desktop User Manual

This manual covers the retained-mode visual tree, virtualized grids, plotting canvas, windowing/input, and audio HAL in `src/Glacier.Desktop`.

---

## 1. Visual Tree, Containers & Controls (`Glacier.Desktop.UI`)

Every element derives from `VisualNode` (`Measure`, `Arrange`, `Render`):

- **Containers:**
  - `DockPanel` (`DockPosition.Top`, `Bottom`, `Left`, `Right`, `Fill`)
  - `FlexRow(spacing)` / `FlexColumn(spacing)`
  - `Panel` (`BackgroundColor` using `Color4`)
- **Controls:**
  - `MenuBar` / `MenuItem`
  - `StatusBar`
  - `DesktopButton`
  - `TextBlock`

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

`VirtualDataGrid` reads only the visible row window using `VirtualRowSpan` without cloning the backing `DataFrame` columns. Nested mouse-wheel events automatically route to scrollable grids via hit testing.

### Embedding `Glacier.Plot` Figures

```csharp
var figure = new Figure { Title = "Latency" };
figure.PlotLine(df.Columns[0], df.Columns[1], label: "Signal");
var chart = new PlotCanvas(figure) { Height = 300f };
```

---

## 3. Windowing, Renderers & Input (`Glacier.Desktop.Windowing`)

- **`GlacierWindow(title, width, height)`:** Hosts `RootVisual`, processes OS input events, executes `Step(deltaTime)` (measure/arrange/render), and presents frames cleanly (`Dispose()` releases native window handles).
- **`GlacierGraphicsRenderer` & `HeadlessWindowRenderer`:** Share one `Glacier.Graphics` rendering pipeline supporting direct `ISwapchain` backbuffer presentation or offscreen headless software frames for tests and CI.
- **Input Polling (`Glacier.Desktop.Windowing.Input`):** `InputPoller`, `InputState`, `KeyboardState`, `MouseState`, `GamepadState`, and `IInputReceiver`.

---

## 4. Layout Kernels (`Glacier.Desktop.Layout`)

`LayoutKernels` provides contiguous row arrangement helpers:

- `LayoutKernels.ArrangeHorizontalRow(Span<LayoutBox> boxes, float startX, float spacing)`
- `LayoutKernels.ArrangeHorizontalRowSoA(ReadOnlySpan<float> desiredWidths, Span<float> actualXs, float startX, float spacing)` — Separates widths from full `LayoutBox` structs so AVX-512 scans achieve maximum memory bandwidth (`3.02x` over scalar on 10,000 boxes).

---

## 5. Audio HAL (`Glacier.Desktop.Audio`)

```csharp
using Glacier.Desktop.Audio;

using IAudioDevice device = AudioFactory.CreateDefaultDevice(sampleRate: 48000, channels: 2);
using IAudioStream stream = AudioFactory.CreateStream(sampleRate: 48000, channels: 2, bufferCapacity: 16384);
```

`AudioFactory` selects WASAPI on Windows, ALSA on Linux, or CoreAudio on macOS/iOS, falling back transparently to `SimulatedAudioDevice` (backed by lock-free `SpscAudioRingBuffer`) in headless environments.
