# Glacier.Desktop Architecture

`Glacier.Desktop` unifies a dirty-tracked retained-mode visual tree, CSS Flexbox/Grid and AVX-512 Kogge-Stone layout, pure C# OpenType text shaping, virtualized columnar data grids, and hardware-accelerated swapchain presentation (`D3D12` + `DirectComposition`, `Vulkan WSI`, `Metal`) in one Native AOT-compatible C# stack built on `Glacier.Graphics 2.0.0`, `Glacier.Plot 2.0.0`, and `Glacier.Polaris`.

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
    Input["OS / InputPoller / IME Events"] --> Router["UiInputRouter (Focus, Capture, Popups)"]
    Router --> Tree["Retained VisualNode Tree (Dirty Flags + PerMonitorV2 DPI)"]
    Tree --> Layout["FlexLayoutEngine / GridLayoutEngine + LayoutKernels (AVX-512)"]
    Text["OpenTypeShaper / FontCollection / TextLayout"] <-->|Measure & Wrap| Layout
    Polaris["Glacier.Polaris DataFrame"] -->|VirtualRowSpan| Grid["VirtualDataGrid"]
    Plot["Glacier.Plot 2.0.0 Figure"] -->|Dirty-Tracked| Canvas["PlotCanvas"]
    Layout --> Rend["GlacierGraphicsRenderer / HeadlessWindowRenderer"]
    Grid --> Rend
    Canvas --> Rend
    Rend -->|IGpuSwapchain / CurrentBackBuffer| Out["D3D12Swapchain, VulkanSwapchain, MetalSwapchain, or SoftwareSwapchain"]
```

---

## Subsystem Highlights

1. **Dual-Path `IGpuSwapchain` & Native Presentation:**
   - `IGpuSwapchain` extends `ISwapchain` with `SwapchainNativeTarget`, `SwapchainColorSpace` (`Srgb8`, `ScRgbFp16`, `Hdr10Bt2020`), `SwapchainPixelFormat`, `RectI` dirty-rectangle damage tracking, and `AcquireNativeTarget` while preserving `CurrentBackBuffer` for `GlacierGraphicsRenderer` and `HeadlessWindowRenderer`.
   - `D3D12Swapchain` uses COM-vtable `ID3D12Device`, `ID3D12CommandQueue`, `IDXGISwapChain4` (`FLIP_SEQUENTIAL` for DirectComposition dirty-rect `Present1` and `FLIP_DISCARD` for HWND tearing), `GetFrameLatencyWaitableObject`, `scRGB FP16`/`HDR10` color spaces, and persistently mapped `D3D12_HEAP_TYPE_UPLOAD` staging buffers.
   - `VulkanSwapchain` manages `VkInstance`, `VkSurfaceKHR` (Win32/X11/Wayland), `VkPhysicalDevice`, `VkDevice`, `VkSwapchainKHR`, `VK_EXT_hdr_metadata`, and semaphore/fence synchronization; `MetalSwapchain` binds `MTLCommandQueue` and `CAMetalDrawable` on Apple platforms and throws `PlatformNotSupportedException` elsewhere.
   - `SoftwareSwapchain` provides the headless and CPU fallback path (`Win32Window` swizzles RGBA to BGRA via `Vector128.Shuffle`).
2. **Flex/Grid Solver & SIMD Kogge-Stone Layout (`LayoutKernels`):**
   - `FlexLayoutEngine` and `GridLayoutEngine` solve multi-pass CSS Flexbox (`Wrap`, `Grow`, `Shrink`, `JustifyContent`, `AlignItems`) and `Px`/`Fr`/`Auto` Grid tracks with `LayoutCache` (`0 B` steady-state cached allocations).
   - For uniform sequential rows, `LayoutKernels` executes `O(log2 N)` Kogge-Stone parallel prefix sums across 16-lane `Vector512<float>` (AVX-512F) and 8-lane `Vector256<float>` (AVX2) registers. `ArrangeHorizontalRowSoA` operates over packed `DesiredWidth` float arrays (`3.18x` speedup over scalar at `10,000` elements).
3. **Pure C# OpenType Text, DPI Scaling & Event-Driven Windowing:**
   - `FontCollection`, `OpenTypeShaper` (`kern`/`GPOS`/`GSUB` shaping), and `TextLayout` handle word wrapping, caret geometry, and range hit-testing using allocation-free spans.
   - `Win32Window` runs `[UnmanagedCallersOnly]` `WNDPROC` callbacks, `PerMonitorV2` DPI tracking (`DisplayScaleInfo`, `IDpiAwareWindow`), `Imm32` IME composition positioning, `Win32Clipboard`/`InMemoryClipboard`, and `MsgWaitForMultipleObjectsEx` event-driven idle waits.
   - `VisualNode` tracks measure/arrange/visual dirty flags, `ClipToBounds`, `Opacity`, `ZIndex`, focus navigation, `PopupOverlayHost`, and `UiInputRouter` routing.
4. **AOT-Clean Platform & Audio HAL:**
   - All OS native calls across Win32, X11, Wayland, Cocoa, Metal, DXGI, D3D12, CoreAudio, ALSA, WASAPI, and Android use source-generated `[LibraryImport]` P/Invokes with `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>` and `<EnableAotAnalyzer>true</EnableAotAnalyzer>` (`0` `IL2xxx`/`IL3xxx` warnings under `PublishAot=true`).
