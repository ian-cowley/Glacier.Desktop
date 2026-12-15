# Changelog

All notable changes to `Glacier.Desktop` are documented here.

## v2.0.1

- Updated upstream `Glacier.Graphics` and `Glacier.Plot` NuGet package dependencies to `2.0.0`.
- Refreshed `docs/architecture.md`, `docs/manual.md`, and `docs/tutorials/01_getting_started.md` for `v2.0` GPU swapchains, Flex/Grid layout, OpenType text shaping, interactive widgets, and `2.0.0` dependencies.

## v2.0.0

- **Dual-Path `IGpuSwapchain` & Real GPU Hardware Presentation**:
  - Added `IGpuSwapchain : ISwapchain`, `SwapchainNativeTarget`, `SwapchainColorSpace` (`Srgb8`, `ScRgbFp16`, `Hdr10Bt2020`), `SwapchainPixelFormat`, and `RectI` dirty-rectangle contracts while keeping zero-breakage `ISwapchain.CurrentBackBuffer` compatibility.
  - Replaced GDI `StretchDIBits` paths in `D3D12Swapchain` with real COM-vtable `ID3D12Device`, `ID3D12CommandQueue`, `IDXGISwapChain4` (`FLIP_SEQUENTIAL` for DirectComposition dirty-rect `Present1` and `FLIP_DISCARD` for HWND tearing), OS `GetFrameLatencyWaitableObject`, `scRGB FP16` / `HDR10` color spaces, and persistently mapped `D3D12_HEAP_TYPE_UPLOAD` staging buffers.
  - Implemented real `VulkanSwapchain` (`VkInstance`, `VkSurfaceKHR` on Win32/X11/Wayland, `VkPhysicalDevice`, `VkDevice`, `VkSwapchainKHR`, `VK_EXT_hdr_metadata`, host-visible staging + semaphore/fence sync) and hardware-gated `MetalSwapchain` (`MTLCommandQueue` / `CAMetalDrawable`, throwing `PlatformNotSupportedException` outside Apple platforms).
- **Retained UI, DPI Scaling & Event-Driven Windowing**:
  - Added `DisplayScaleInfo`, `IDpiAwareWindow`, and `PerMonitorV2` DPI handling in `Win32Window` alongside `[UnmanagedCallersOnly]` `WNDPROC` callbacks, `Imm32` IME composition positioning, `Win32Clipboard` / `InMemoryClipboard`, and `MsgWaitForMultipleObjectsEx` event-driven idle waits.
  - Added `VisualNode` dirty invalidation, `ClipToBounds`, `Opacity`, `ZIndex`, focus navigation, margin layout fixes, `PopupOverlayHost`, unified `UiInputRouter`, and dirty-tracked `PlotCanvas`.
- **Taffy-Grade Flex/Grid Layout & Pure C# OpenType Text**:
  - Added `FlexLayoutEngine`, `GridLayoutEngine`, `LayoutStyle`, `LayoutCache` (`0 B` steady-state measure/arrange allocations), and `GridPanel`.
  - Added `FontCollection`, `OpenTypeShaper` (`kern`/`GPOS`/`GSUB` shaping), and `TextLayout` (word wrapping, caret geometry, and range hit-testing).
- **Interactive Widget Kit & `VirtualDataGrid` Enhancements**:
  - Added `ScrollView`, `TextBox` (selection, caret blink, undo/redo, clipboard, IME), `CheckBox`, `RadioButton`, `ToggleSwitch`, `Slider`, `ComboBox`, `TreeView`, `SplitView`, `TabControl`, `DialogOverlay`, and `NativeFileDialog`.
  - Upgraded `VirtualDataGrid` with zero-copy index sort indirection, interactive column resizing, horizontal scrolling, and keyboard/clipboard navigation.
- **Native AOT Analyzer Enforcement**:
  - Enabled `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>` and `<EnableAotAnalyzer>true</EnableAotAnalyzer>` on `Glacier.Desktop.csproj`, verified at `0` `IL2xxx`/`IL3xxx` warnings under `PublishAot=true` (`win-x64`).

## v1.2.6

- Aligned `Glacier.Plot` (`1.2.5`) package dependency.

## v1.2.5

- Aligned `Glacier.Plot` (`1.2.4`) package dependency.

## v1.2.4

- Aligned `Glacier.Plot` (`1.2.3`) and `Glacier.Polaris` (`1.2.7`) package dependencies.

## v1.2.3

- Migrated all remaining platform P/Invokes (X11, ObjC, CoreAudio, ALSA, WASAPI, Android, Metal, DXGI, D3D12) to source-generated `[LibraryImport]` for Native AOT trimming.

## v1.1.0

- Added SIMD `Vector128.Shuffle` RGBA-to-BGRA Win32 GDI presentation and deterministic `HWND` disposal in `Win32Window`.
- Unified `GlacierGraphicsRenderer` and `HeadlessWindowRenderer` over `ISwapchain`.
- Added nested `VirtualDataGrid` mouse-wheel event routing via hit testing.
- Aligned `Glacier.Graphics`, `Glacier.Plot`, and `Glacier.Polaris` dependencies.
