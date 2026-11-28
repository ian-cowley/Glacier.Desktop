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

## Measured Results

| Workload | Scope / Resolution | Mean Latency | Throughput / Frame Rate |
| :--- | :--- | ---: | ---: |
| Scalar Row Arrange Baseline | 10,000 `LayoutBox` structs (`50,000` iters) | 6.217 us | 1,608.49 M boxes/s |
| AVX-512 AoS Row Arrange | 10,000 `LayoutBox` structs (`50,000` iters) | 8.720 us | 1,146.80 M boxes/s (`0.71x` vs Scalar) |
| AVX-512 SoA Row Arrange | 10,000 packed widths (`50,000` iters) | 2.060 us | 4,855.21 M boxes/s (`3.02x` vs Scalar, `4.23x` vs AoS) |
| `VirtualDataGrid` Slice & Render | 1,000,000 rows, `1280x800`, `500` frames | 1.840 ms/frame | 543.6 FPS |
| Full Visual Tree `GlacierWindow.Step` | Menu + StatusBar + 20-button `FlexRow` + Panel (`1280x800`, `500` frames) | 6.706 ms/frame | 149.1 FPS |
