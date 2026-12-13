# Glacier.Desktop Architecture

`Glacier.Desktop` unifies retained-mode UI layout, vectorized prefix-scan arrangement, virtualized columnar rendering, and source-generated Native AOT platform HALs in one C# stack.

---

## Frame Execution Loop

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
    Input["OS / InputPoller Events"] --> Tree["VisualNode Tree (DockPanel, FlexRow, Grid)"]
    Tree --> Layout["LayoutKernels (AVX-512 / AVX2 Kogge-Stone Scan)"]
    Polaris["Glacier.Polaris DataFrame"] -->|Viewport Slice| Grid["VirtualDataGrid"]
    Plot["Glacier.Plot Figure"] --> Canvas["PlotCanvas"]
    Layout --> Rend["GlacierGraphicsRenderer (LinearFramebuffer)"]
    Grid --> Rend
    Canvas --> Rend
    Rend -->|Vector128.Shuffle RGBA->BGRA / Swapchain| Out["GlacierWindow or HeadlessWindowRenderer"]
```

---

## Subsystem Highlights

1. **SIMD Kogge-Stone Layout (`LayoutKernels`):**
   - Computing `actualX[i] = sum(width[0..i-1] + spacing)` is a sequential data dependency for scalar code. `LayoutKernels` runs `O(log2 N)` Kogge-Stone parallel prefix sums across 16-lane `Vector512<float>` (AVX-512F) and 8-lane `Vector256<float>` (AVX2) registers.
   - `ArrangeHorizontalRowSoA` operates over packed `DesiredWidth` float arrays instead of 16-byte AoS `LayoutBox` structs, eliminating vector gather overhead (`3.02x` speedup over scalar at 10,000 elements).
2. **Unified Swapchain & Win32 Presentation:**
   - `GlacierGraphicsRenderer` targets `ISwapchain`, and `HeadlessWindowRenderer` delegates directly to it so live desktop windows and headless CI test snapshots run identical rendering paths.
   - On Windows GDI paths, `Win32Window` swizzles RGBA framebuffer scanlines to Win32 `BI_RGB` BGRA in registers via `Vector128.Shuffle` (`PSHUFB` / `TBL`).
3. **AOT-Clean Platform HAL:**
   - All OS native calls across X11, ObjC, Metal, DXGI, D3D12, CoreAudio, ALSA, WASAPI, and Android use source-generated `[LibraryImport]` P/Invokes with zero runtime `DllImport` marshaling stubs.
