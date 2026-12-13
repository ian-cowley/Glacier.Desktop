![Glacier.Desktop Banner](assets/banner.jpg)

# Glacier.Desktop

[![NuGet CI](https://github.com/ian-cowley/Glacier.Desktop/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Desktop/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Desktop.svg)](https://www.nuget.org/packages/Glacier.Desktop/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)](https://dotnet.microsoft.com/)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-Ready-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)
[![Glacier Ecosystem](https://img.shields.io/badge/Glacier-Ecosystem-0891b2.svg)](https://github.com/ian-cowley/Glacier.Ecosystem)

`Glacier.Desktop` is a retained-mode desktop UI engine, 1,000,000-row virtualized data grid, and cross-platform windowing and audio HAL built in pure C# for `.NET 10+` Native AOT.

It arranges visual trees with AVX-512/AVX2 Kogge-Stone prefix scans (`LayoutKernels`), renders UI frames through `Glacier.Graphics`, embeds `Glacier.Plot` figures, and binds OS bindings across Win32, X11, Metal, WASAPI, ALSA, and CoreAudio using source-generated `[LibraryImport]` P/Invokes.

![Glacier.Desktop Overview](assets/overview.jpg)

| Enterprise Analytics Dashboard | 1,000,000-Row Virtualized DataGrid |
| :---: | :---: |
| ![Glacier Desktop Overview](docs/images/demo_desktop_overview.png) | ![Virtualized Scrolled DataGrid](docs/images/demo_desktop_scrolled_grid.png) |

## Quick Start

```powershell
dotnet add package Glacier.Desktop
```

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

using var window = new GlacierWindow("Glacier Analytics Console", 1400, 900) { RootVisual = root };
window.Show();
window.Step(1f / 120f);
```

## Key Capabilities

| Area | Core Types | Engineering Edge |
| :--- | :--- | :--- |
| **SIMD Layout** | `LayoutKernels`, `ArrangeHorizontalRowSoA`, `LayoutBox` | `O(log2 N)` AVX-512F / AVX2 Kogge-Stone parallel prefix scans (`3.02x` over scalar) |
| **1M-Row Grids & Plots** | `VirtualDataGrid`, `PolarisGridBridge`, `PlotCanvas` | Reads visible `VirtualRowSpan` slices without cloning `DataFrame` columns |
| **Controls & Containers** | `DockPanel`, `FlexRow`, `FlexColumn`, `MenuBar`, `StatusBar`, `DesktopButton` | Retained-mode `VisualNode` tree with nested wheel hit-testing |
| **Windowing & Audio HAL** | `GlacierWindow`, `HeadlessWindowRenderer`, `InputPoller`, `AudioFactory` | Source-generated `[LibraryImport]` bindings (`WASAPI`, `ALSA`, `CoreAudio`, headless fallback) |

## Benchmarks

Measured in `Release` on Windows 11 (`AMD Ryzen AI 9 HX 370`, AVX-512) via `Glacier.Desktop.Benchmarks --standalone`:

| Workload | Scope | Measured Result | Speedup / FPS |
| :--- | :--- | ---: | ---: |
| Scalar Row Arrange | 10,000 `LayoutBox` elements | 6.217 us | 1.00x |
| AVX-512 SoA Row Arrange | 10,000 width floats (`ArrangeHorizontalRowSoA`) | 2.060 us | 3.02x vs Scalar |
| `VirtualDataGrid` Render | 1M Polaris rows, `1280x800` viewport | 1.840 ms/frame | 543.6 FPS |
| Full Visual Tree Step | `GlacierWindow.Step` (`1280x800`) | 6.706 ms/frame | 149.1 FPS |

## Go Deeper

- [Tutorial 01: Getting Started](docs/tutorials/01_getting_started.md) — run the sample app in headless or interactive mode and build a grid window
- [User Manual](docs/manual.md) — containers, controls, `VirtualDataGrid`, `PlotCanvas`, windowing, input, and audio HAL
- [Architecture](docs/architecture.md) — Kogge-Stone SIMD prefix scans, `Vector128.Shuffle` RGBA->BGRA blit, and swapchains
- [Benchmarks](docs/benchmarks.md) and [Changelog](CHANGELOG.md) — workstation specs and release history (`v1.2.6`)
- [Sample Application](samples/Glacier.Desktop.Sample/Program.cs) — runnable 1M-row dashboard (`--headless` supported)

## Part of the Glacier Ecosystem

`Glacier.Desktop` connects native windowing and UI layout directly to the [Glacier Ecosystem](https://github.com/ian-cowley/Glacier.Ecosystem):

- [Glacier.Graphics](https://github.com/ian-cowley/Glacier.Graphics) — pure managed vector rasterizer driving `GlacierGraphicsRenderer`
- [Glacier.Plot](https://github.com/ian-cowley/Glacier.Plot) — high-density figures hosted inside `PlotCanvas`
- [Glacier.Polaris](https://github.com/ian-cowley/Glacier.Polaris) — columnar `DataFrame` backend for `VirtualDataGrid`
- [Glacier.Game](https://github.com/ian-cowley/Glacier.Game) — builds its fixed-step game loop and audio mixer on `Glacier.Desktop`

## Credits & Support

Created by **Ian Cowley** — **[Glacier Software](https://glaciersoftware.dev/)** · MIT License ([LICENSE](LICENSE))  
Developed with Antigravity (Google DeepMind) and Claude.

- **Website & Docs:** [glaciersoftware.dev](https://glaciersoftware.dev/)
- **All Repositories:** [github.com/ian-cowley](https://github.com/ian-cowley)
- **GitHub Sponsors:** [github.com/sponsors/ian-cowley](https://github.com/sponsors/ian-cowley)
- **Buy Me a Coffee:** [buymeacoffee.com/glaciersoftware](https://buymeacoffee.com/glaciersoftware)
