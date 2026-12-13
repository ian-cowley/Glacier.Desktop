# Tutorial: Getting Started with Glacier.Desktop

This tutorial walks through building `Glacier.Desktop`, running the 1M-row dashboard sample in headless or windowed mode, and wiring a retained-mode `DockPanel` window.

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

## Step 3: Build a Grid + Plot Window

Combine `VirtualDataGrid` and `PlotCanvas` inside a `DockPanel`:

```csharp
using Glacier.Desktop.Grids;
using Glacier.Desktop.Interop;
using Glacier.Desktop.UI.Containers;
using Glacier.Desktop.Windowing;
using Glacier.Plot.Figures;
using Glacier.Plot.Interop;

var df = PolarisGridBridge.CreateSyntheticBenchmarkFrame(100_000);

var figure = new Figure { Title = "Telemetry" };
figure.PlotLine(df.Columns[0], df.Columns[1], label: "Signal");

var root = new DockPanel();
root.Add(new PlotCanvas(figure) { Height = 260f }, DockPosition.Bottom);
root.Add(new VirtualDataGrid { SourceDataFrame = df }, DockPosition.Fill);

using var window = new GlacierWindow("Quickstart Console", 1280, 800) { RootVisual = root };
window.Show();
window.Step(1f / 60f);
```

## Step 4: Next Stops

- Read [`docs/manual.md`](../manual.md) for `LayoutKernels.ArrangeHorizontalRowSoA`, `InputPoller`, and `AudioFactory`.
- Read [`docs/architecture.md`](../architecture.md) for Kogge-Stone SIMD prefix scans and swapchain rendering.
