# Tutorial: Getting Started with Glacier.Desktop

This tutorial walks through building `Glacier.Desktop` (`v2.0.1` with `Glacier.Graphics 2.0.0` and `Glacier.Plot 2.0.0`), running the 1M-row dashboard sample in headless or windowed mode, and wiring a retained-mode UI window.

## Prerequisites

- **.NET 10 SDK** installed on Windows, Linux, or macOS.
- Repository cloned locally (or `dotnet add package Glacier.Desktop`).

## Step 1: Build and Test the Solution

From the `Glacier.Desktop` root directory:

```powershell
dotnet build Glacier.Desktop.slnx -c Release
dotnet test Glacier.Desktop.slnx -c Release
```

## Step 2: Run the Sample Dashboard

Run the sample in headless benchmark mode (safe on CI or SSH) or open the live desktop window:

```powershell
# Headless mode
dotnet run --project samples/Glacier.Desktop.Sample/Glacier.Desktop.Sample.csproj -c Release -- --headless

# Interactive desktop window
dotnet run --project samples/Glacier.Desktop.Sample/Glacier.Desktop.Sample.csproj -c Release
```

## Step 3: Build a Grid + Plot Window with Interactive Controls

Combine `VirtualDataGrid`, `PlotCanvas`, `FlexRow`, and interactive controls (`TextBox`, `DesktopButton`, `TabControl`) inside a `DockPanel`:

```csharp
using Glacier.Desktop.Grids;
using Glacier.Desktop.Interop;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.UI.Controls;
using Glacier.Desktop.Windowing;
using Glacier.Plot.Figures;
using Glacier.Plot.Interop;

var df = PolarisGridBridge.CreateSyntheticBenchmarkFrame(100_000);

var figure = new Figure { Title = "Telemetry" };
figure.PlotLine(df.Columns[0], df.Columns[1], label: "Signal");

var toolbar = new FlexRow(8f) { Height = 36f };
toolbar.Add(new TextBox { HintText = "Filter series...", Width = 240f });
toolbar.Add(new DesktopButton("Refresh"));

var root = new DockPanel();
root.Add(toolbar, DockPosition.Top);
root.Add(new PlotCanvas(figure) { Height = 260f }, DockPosition.Bottom);
root.Add(new VirtualDataGrid { SourceDataFrame = df }, DockPosition.Fill);

using var window = new GlacierWindow("Quickstart Console", 1280, 800) { RootVisual = root };
window.Show();
window.Step(1f / 60f);
```

## Step 4: Next Stops

- Read [Tutorial 02: v2.0.0 Architecture Deep Dive](02_v2_deep_dive.md) for `IGpuSwapchain` D3D12/Vulkan targets, `FlexLayoutEngine`/`GridLayoutEngine`, OpenType/IME shaping, and `0 B` widget allocation probes.
- Read [`docs/manual.md`](../manual.md) for `GridPanel`, `ScrollView`, `FlexLayoutEngine`, `OpenTypeShaper`, `IGpuSwapchain`, `InputPoller`, and `AudioFactory`.
- Read [`docs/architecture.md`](../architecture.md) for `D3D12Swapchain`/`VulkanSwapchain`/`MetalSwapchain`, Kogge-Stone SIMD prefix scans, and `PerMonitorV2` DPI scaling.
- Read [`docs/benchmarks.md`](../benchmarks.md) for `v2.0` Release workstation measurements and Native AOT validation results.
