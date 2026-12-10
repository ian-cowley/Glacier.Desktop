![Glacier.Desktop Banner](assets/banner.jpg)

# Glacier.Desktop

[![NuGet CI](https://github.com/ian-cowley/Glacier.Desktop/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Desktop/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Desktop.svg)](https://www.nuget.org/packages/Glacier.Desktop/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)
![NativeAOT](https://img.shields.io/badge/NativeAOT-Ready-brightgreen.svg)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)

`Glacier.Desktop` is a retained-mode desktop UI engine, virtualized data grid, and cross-platform windowing/audio HAL built in pure C# for .NET 10+ Native AOT. It renders UI trees via `Glacier.Graphics`, embeds `Glacier.Plot` charts, slices 1,000,000-row `Glacier.Polaris` DataFrames without UI virtualization stutter, and computes flexbox layout passes with AVX-512 / AVX2 Kogge-Stone prefix scans.

---

## Install

```bash
dotnet add package Glacier.Desktop
```

Or build and test from source:

```bash
git clone https://github.com/ian-cowley/Glacier.Desktop.git
cd Glacier.Desktop
dotnet test Glacier.Desktop.slnx -c Release
```

---

## Visual Gallery

| Enterprise Analytics Dashboard | 1,000,000-Row Virtualized DataGrid |
| :---: | :---: |
| ![Glacier Desktop Overview](docs/images/demo_desktop_overview.png) | ![Virtualized Scrolled DataGrid](docs/images/demo_desktop_scrolled_grid.png) |
| *Retained-mode window with MenuBar, FlexRow toolbar, PlotCanvas, and VirtualDataGrid* | *Viewport scrolling through 1,000,000 Polaris DataFrame rows with row selection* |

---

## Quick Start

```csharp
using Glacier.Desktop.Grids;
using Glacier.Desktop.Interop;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.Windowing;
using Glacier.Plot.Figures;
using Glacier.Plot.Interop;

var df = PolarisGridBridge.CreateSyntheticBenchmarkFrame(1_000_000);

var figure = new Figure { Title = "Live Telemetry" };
figure.PlotLine(df.Columns[0], df.Columns[1], label: "Signal");

var root = new DockPanel();
root.Add(new PlotCanvas(figure) { Height = 300f }, DockPosition.Bottom);
root.Add(new VirtualDataGrid { SourceDataFrame = df }, DockPosition.Fill);

using var window = new GlacierWindow("Glacier Analytics Console", 1400, 900)
{
    RootVisual = root
};
window.Show();
window.Step(1f / 120f);
```

---

## What You Can Do

- **SIMD Kogge-Stone Layout (`LayoutKernels`):** Measure and arrange large sibling container rows in Structure-of-Arrays (`ArrangeHorizontalRowSoA`) or `LayoutBox` spans using AVX-512F and AVX2 parallel prefix scans.
- **1M-Row Virtual DataGrid & Charts:** Bind `Glacier.Polaris.DataFrame` tables directly to `VirtualDataGrid` via `PolarisGridBridge` and embed interactive `Glacier.Plot` figures with `PlotCanvas`.
- **Retained-Mode Controls & Containers:** Compose interfaces with `DockPanel`, `FlexRow`, `FlexColumn`, `Panel`, `MenuBar`, `StatusBar`, `DesktopButton`, and `TextBlock`.
- **Windowing, Input & Low-Latency Audio HAL:** Present frames through `GlacierWindow` / `HeadlessWindowRenderer` / `GlacierGraphicsRenderer`, poll keyboard/mouse/gamepad via `InputPoller`, and stream audio via `AudioFactory` (`WASAPI`, `ALSA`, `CoreAudio`, or `SimulatedAudioDevice`).

---

## Platform & Compatibility

- **Runtime:** .NET 10 (`net10.0`), `IsAotCompatible=true`.
- **Native Interop:** All OS bindings (Win32/GDI, X11, ObjC/Metal, DXGI/D3D12, CoreAudio, ALSA, WASAPI) use source-generated `[LibraryImport]` P/Invokes for Native AOT trimming.
- **Cross-Platform:** Core library, headless renderer, and simulated audio run cleanly across Windows and Linux CI runners.

---

## Benchmarks

Measured in `Release` on Windows 11 with an AMD Ryzen AI 9 HX 370 (AVX-512). Reproduce with `dotnet run --project benchmarks/Glacier.Desktop.Benchmarks/Glacier.Desktop.Benchmarks.csproj -c Release -- --standalone`:

| Workload | Scope | Measured Result | Speedup / Frame Rate |
| :--- | :--- | ---: | ---: |
| Scalar Row Arrange | 10,000 `LayoutBox` elements | 6.217 us (`1,608.49 M boxes/s`) | 1.00x |
| AVX-512 AoS Row Arrange | 10,000 `LayoutBox` elements | 8.720 us (`1,146.80 M boxes/s`) | 0.71x vs Scalar |
| AVX-512 SoA Row Arrange | 10,000 width floats (`ArrangeHorizontalRowSoA`) | 2.060 us (`4,855.21 M boxes/s`) | 3.02x vs Scalar |
| `VirtualDataGrid` Render | 1,000,000 Polaris rows, `1280x800` viewport | 1.840 ms/frame | 543.6 FPS |
| Full Visual Tree Step | `GlacierWindow.Step` (`1280x800` UI + render) | 6.706 ms/frame | 149.1 FPS |

See [the full benchmark suite](docs/benchmarks.md) for BenchmarkDotNet instructions and workstation specs.

---

## Documentation

- [User Manual](docs/manual.md) — Visual tree containers, controls, `VirtualDataGrid`, `PlotCanvas`, windowing, input, and audio HAL
- [Architecture](docs/architecture.md) — Kogge-Stone SIMD prefix scans, `Vector128.Shuffle` RGBA->BGRA GDI blit, and swapchain abstraction
- [Benchmarks](docs/benchmarks.md) — Workstation specs and reproducible Release benchmarks
- [Changelog](CHANGELOG.md) — Release history (`v1.2.3`)

---

## License & Credits

Licensed under the [MIT License](LICENSE).

Developed by Ian Cowley, Antigravity (Google DeepMind) and Claude.
