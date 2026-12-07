# Changelog

All notable changes to `Glacier.Desktop` are documented here.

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
