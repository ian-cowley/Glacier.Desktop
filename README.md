![Glacier.Desktop Banner](assets/banner.jpg)

# Glacier.Desktop

[![NuGet CI](https://github.com/ian-cowley/Glacier.Desktop/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Desktop/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Desktop.svg)](https://www.nuget.org/packages/Glacier.Desktop/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)](https://dotnet.microsoft.com/)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-Ready-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)
[![Glacier Ecosystem](https://img.shields.io/badge/Glacier-Ecosystem-0891b2.svg)](https://github.com/ian-cowley/Glacier.Ecosystem)

`Glacier.Desktop` is a Native AOT (`IsAotCompatible`, zero reflection, `[LibraryImport]`) retained-mode desktop UI engine, hardware swapchain/composition runtime (`D3D12` + `DirectComposition`, `Vulkan WSI`, `Metal`), 1,000,000-row virtualized data grid, and cross-platform windowing and audio HAL built in pure C# for `.NET 10+`.

It combines dual-path `IGpuSwapchain` presentation (real `IDXGISwapChain4`, `VkSwapchainKHR`, `CAMetalDrawable` with `HDR10`/`scRGB FP16` and dirty-rectangle `Present1`), Taffy-grade CSS Flexbox + Grid layout + AVX-512/AVX2 Kogge-Stone prefix scans (`LayoutKernels`), pure C# `OpenTypeShaper` (`kern`/`GPOS`/`GSUB`) text shaping, a full interactive widget kit, `PerMonitorV2` DPI scaling, and `Glacier.Graphics`/`Glacier.Plot` integration across Win32, X11, Wayland, Cocoa, WASAPI, ALSA, and CoreAudio.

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
| **GPU Swapchains & Composition** | `IGpuSwapchain`, `D3D12Swapchain`, `VulkanSwapchain`, `MetalSwapchain` | Native D3D12/DXGI 1.6 + DirectComposition (`Present1` dirty rects, `GetFrameLatencyWaitableObject`, `scRGB FP16`/`Hdr10Bt2020`), Vulkan WSI + `VK_EXT_hdr_metadata`, Metal `CAMetalDrawable`, and zero-copy `AcquireNativeTarget` |
| **SIMD, Flex & Grid Layout** | `LayoutKernels`, `FlexLayoutEngine`, `GridLayoutEngine`, `LayoutCache` | AVX-512F / AVX2 Kogge-Stone prefix scans (`3.18x` over scalar), CSS Flexbox (`Wrap`/`Grow`/`Shrink`), and `Px`/`Fr`/`Auto` Grid solver (`0 B` steady-state cache) |
| **OpenType Text & IME** | `OpenTypeShaper`, `FontCollection`, `TextLayout`, `IClipboard` | Pure C# `kern`/`GPOS`/`GSUB` shaping, grapheme/word wrapping, caret hit-testing, Win32 `Imm32` IME candidate positioning, and `CF_UNICODETEXT` clipboard |
| **Interactive Widget Kit** | `TextBox`, `ScrollView`, `ComboBox`, `TreeView`, `SplitView`, `TabControl`, `Slider`, `CheckBox`, `DialogOverlay` | Full focus/tab navigation, `UiInputRouter` pointer capture & popups, dirty-tracked rendering, and `PerMonitorV2` DPI scaling (`IDpiAwareWindow`, `DisplayScaleInfo`) |
| **1M-Row Grids & Plots** | `VirtualDataGrid`, `PolarisGridBridge`, `PlotCanvas` | Zero-copy `VirtualRowSpan` slicing, zero-copy sort indirection, interactive column resize, horizontal scroll, keyboard nav, and dirty-tracked plots |
| **Windowing & Audio HAL** | `GlacierWindow`, `Win32Window`, `X11Window`, `WaylandWindow`, `CocoaWindow`, `AudioFactory` | `[UnmanagedCallersOnly]` Win32 `WNDPROC`, `MsgWaitForMultipleObjectsEx` event-driven idle loop, and `[LibraryImport]` audio (`WASAPI`, `ALSA`, `CoreAudio`, headless fallback) |

## Benchmarks

Measured in `Release` on Windows 11 (`AMD Ryzen AI 9 HX 370`, AVX-512, RTX 4060 / Radeon 890M) via `Glacier.Desktop.Benchmarks --standalone`:

| Workload | Scope | Measured Result | Speedup / FPS |
| :--- | :--- | ---: | ---: |
| Scalar Row Arrange | 10,000 `LayoutBox` elements | 6.904 us | 1.00x |
| AVX-512 SoA Row Arrange | 10,000 width floats (`ArrangeHorizontalRowSoA`) | 2.170 us | 3.18x vs Scalar |
| `FlexLayoutEngine` (1,000 nodes) | Wrap + Grow (`68.12 us` cold) / Cached | 62.45 us | 0 B alloc |
| `OpenTypeShaper` & `TextLayout` | 94-char shape / 260px word wrap | 22.19 us / 24.94 us | Zero-alloc spans |
| `VirtualDataGrid` Render | 1M Polaris rows, `1280x800` viewport | 2.462 ms/frame | 406.1 FPS |
| Full Visual Tree Step | `GlacierWindow.Step` (`1280x800`) | 7.972 ms/frame | 125.4 FPS |
| `D3D12Swapchain` `1080p` Present | `1920x1080` DXGI Flip (`vsync: false`) | 0.669 ms/frame | 1494.5 FPS |
| `D3D12` DirectComposition Dirty `Present1` | `1920x1080` `FLIP_SEQUENTIAL` partial flip | 0.162 ms/frame | 6178.1 FPS |

## Go Deeper

- [Tutorial 01: Getting Started](docs/tutorials/01_getting_started.md) — run the sample app in headless or interactive mode and build a grid window
- [User Manual](docs/manual.md) — containers, controls, `VirtualDataGrid`, `PlotCanvas`, windowing, input, and audio HAL
- [Architecture](docs/architecture.md) — Kogge-Stone SIMD prefix scans, `Vector128.Shuffle` RGBA->BGRA blit, and swapchains
- [v2.0.0 Upgrade Plan](docs/V2_UPGRADE_PLAN.md) — v2.0.0 swapchain, layout, text shaping, widget, and Native AOT blueprint
- [Benchmarks](docs/benchmarks.md) and [Changelog](CHANGELOG.md) — workstation specs and release history (`v2.0.0`)
- [Sample Application](samples/Glacier.Desktop.Sample/Program.cs) — runnable 1M-row dashboard (`--headless` supported, Native AOT tested at `3.14 MB` `win-x64` exe)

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
