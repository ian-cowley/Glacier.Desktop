# Glacier.Desktop Empirical Benchmarks

All standalone measurements on this page were executed in `Release` mode (`-c Release`) using `benchmarks/Glacier.Desktop.Benchmarks`.

---

## Reference Workstation

- **CPU:** AMD Ryzen AI 9 HX 370 (12C/24T Zen 5, AVX-512)
- **Discrete GPU:** NVIDIA GeForce RTX 4060 Laptop GPU (8 GB VRAM, `sm_89`)
- **Integrated GPU:** AMD Radeon 890M Graphics (RDNA 3.5)
- **RAM:** 31 GB
- **OS:** Windows 11 (`10.0.26300.0`)
- **Runtime:** `.NET 10.0.15` (`.NET SDK 11.0.100`, Release x64)

---

## How to Reproduce

Run the standalone Release benchmark harness:

```bash
dotnet run --project benchmarks/Glacier.Desktop.Benchmarks/Glacier.Desktop.Benchmarks.csproj -c Release -- --standalone
```

Or run the full BenchmarkDotNet suite (`DesktopBenchmarks` with `[MemoryDiagnoser]` and `[DisassemblyDiagnoser]`):

```bash
dotnet run --project benchmarks/Glacier.Desktop.Benchmarks/Glacier.Desktop.Benchmarks.csproj -c Release
```

---

## Measured Results (`v2.0.0`)

| Workload | Scope / Resolution | Mean Latency | Throughput / Frame Rate |
| :--- | :--- | ---: | ---: |
| Scalar Row Arrange Baseline | 10,000 `LayoutBox` structs (`50,000` iters) | 6.904 us | 1,448.52 M boxes/s |
| AVX-512 AoS Row Arrange | 10,000 `LayoutBox` structs (`50,000` iters) | 9.623 us | 1,039.19 M boxes/s (`0.72x` vs Scalar) |
| AVX-512 SoA Row Arrange | 10,000 packed widths (`50,000` iters) | 2.170 us | 4,608.59 M boxes/s (`3.18x` vs Scalar, `4.43x` vs AoS) |
| `FlexLayoutEngine` (1,000 nodes) | Wrap + Grow cold solve (`2,000` iters) | 68.12 us | ~14,680 solves/s |
| `FlexLayoutEngine` Cached | Steady-state 1,000-node pass (`2,000` iters) | 62.45 us | `0 B` managed allocations |
| `OpenTypeShaper` (`kern`/`GPOS`) | 94-char ASCII/ligature run (`5,000` iters) | 22.19 us | ~45,065 shapes/s |
| `TextLayout` Word Wrap | 94-char wrap @ `260px` width (`5,000` iters) | 24.94 us | ~40,096 builds/s |
| `VirtualDataGrid` Slice & Render | 1,000,000 rows, `1280x800`, `500` frames | 2.462 ms/frame | 406.1 FPS |
| Full Visual Tree `GlacierWindow.Step` | Menu + StatusBar + 20-button `FlexRow` + Panel (`1280x800`, `500` frames) | 7.972 ms/frame | 125.4 FPS |
| `D3D12Swapchain` `1080p` Flip Present | `1920x1080`, `BufferCount=3`, `vsync: false` (`200` frames) | 0.669 ms/frame | 1,494.5 FPS |
| `D3D12Swapchain` DirectComposition Dirty `Present1` | `1920x1080`, `FLIP_SEQUENTIAL`, `256x64` dirty rect (`200` frames) | 0.162 ms/frame | 6,178.1 FPS |

### Native AOT Sample Validation (`win-x64`)

- Published `samples/Glacier.Desktop.Sample` with `-c Release -r win-x64 -p:PublishAot=true`: `0` `IL2xxx`/`IL3xxx` warnings, native binary size `3,136,000` bytes.
- Executed `Glacier.Desktop.Sample.exe --headless`: cold startup `145.80 ms`, `1,000` simulated `1M`-row scroll frames in `9,401.39 ms` (`9.401 ms/frame`, `106.4 FPS`), exit code `0`.
