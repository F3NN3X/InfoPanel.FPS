# Standalone PresentMon integration: investigation and roadmap

Status: **full PresentMon metric set + CSV logging implemented** (v1.5.0).

## Implementation status (v1.5.0)

- **Managed ETW core:** `EtwSessionHost`/`EtwFpsMonitoringService` create one `TraceEventSession` at startup and toggle DxgKrnl/D3D9 providers while tracking.
- **Native frame analysis:** `infopanel-presentmon.dll` is built from PresentMon 2.6.0 `PresentData`/`CommonUtilities` and exposes `ipm_initialize`, `ipm_start_tracking`, `ipm_stop_tracking`, `ipm_poll`, `ipm_poll_telemetry` and `ipm_shutdown`. It uses `MetricsCalculator`/`UnifiedSwapChain` for every useful `FrameMetrics` field: CPU/GPU busy/wait/time/duration, video busy/duration, display/GPU/render latency, displayed time, PC/input/instrumented latency, animation error/time, PSO compiles, present mode/flags, sync interval, tearing, dropped frames and frame type. `ipm_frame_metrics_size`/`ipm_telemetry_size` guard the managed/native ABI.
- **C# integration:** `NativePresentMonMetricsService` polls the native provider; `HybridPerformanceMonitoringService` uses it when available and falls back to the managed ETW service otherwise.
- **Background capture:** the plugin treats the tracked PID as sticky. Alt-tabbing away from a still-running game, including when another fullscreen app is in the foreground, keeps the capture and sensors alive. Capture stops only when the process exits (or when `KeepTrackedAppWhileRunning` is disabled).
- **Graphics API:** PresentMon's `PM_METRIC_PRESENT_RUNTIME` classification (`DirectX (DXGI)` or `Direct3D 9`). No module scanning is used.
- **Configuration:** `InfoPanel.FPS.dll.ini` is reloaded when saved. It controls process exclusions, fullscreen-only capture, background capture, tracked-app stickiness, the frame-type provider, `AdvancedMode` (standard 72 vs advanced 86 sensors), CSV logging (`EnableCsvLog`/`CsvLogPath`) and the no-capture text. AdvancedMode requires a restart because it changes the registered sensor set and ETW provider flags.
- **Build:** `scripts/build-native.ps1` fetches the pinned PresentMon source, bootstraps the pinned vcpkg baseline and builds the DLL with the VS 2022 C++ toolchain. The release workflow runs it before the plugin build. The plugin output keeps `InfoPanel.FPS.dll` and the ini files at the root and moves all dependencies (including the native provider) into `lib\`. The main assembly keeps third-party types out of its metadata so InfoPanel's stock host can enumerate its types, then a module initializer resolves the `lib\` assemblies at runtime.
- **Telemetry:** the native provider links PresentMon's `ControlLib` providers (NVAPI/NVML/ADL/IGCL/WMI) on a dedicated polling thread and exposes GPU power, card power, power limit, voltage, temperature, VR temperature, clock, effective clock, utilization, 3D/compute and media utilization, fan RPM/percent, memory used/total/utilization/temperature/clock/bandwidth, power/temperature/overvoltage percentages and throttle-limit flags. A direct in-process NVML supplement fills fan percent/RPM, board power, the 3D/compute split, memory effective clock/bandwidth and clock-throttle reasons when ControlLib does not. Voltage, memory power/voltage, per-direction memory bandwidth and memory/VR temperature remain zero when the driver's NVML does not expose them. CPU system metrics are intentionally not collected; CPU busy/wait/time remain per-frame PresentData fields.
- **CSV logging:** when `EnableCsvLog=true`, the poll thread appends one row per frame with all native frame fields plus the latest telemetry snapshot. The header is written for new files and the path is reloadable at runtime.
- **Frame generation:** the wrapper enables the Intel-PresentMon provider by default (`EnableFrameTypeProvider`) and labels Intel XeFG and AMD AFMF when the app/driver emits it. PresentMon 2.6.0 does not expose AMD FSR FG or NVIDIA DLSS FG frame types; the current `main` branch adds AMD FSR FG but still has no DLSS FG. DLSS FG titles such as ARC Raiders therefore report `Not available` until PresentMon adds it. The plugin does not read game configs or infer the type from modules. PresentMon's displayed FPS is exposed separately from presented FPS.

## 1. Goal

Make InfoPanel.FPS standalone:

- No Intel PresentMon service, CLI, or other external process.
- Capture frame data in-process.
- Keep the anti-cheat-safe ETW lifecycle introduced in PresentMon 2.5+.
- Expose the full PresentMon metric set (frame, CPU/GPU/video timing, latency, PSO, present metadata and GPU telemetry) without the service. Implemented.

## 2. What was measured

A spike using `Microsoft.Diagnostics.Tracing.TraceEvent` 4.0.2 on .NET 8 produced live data:

```
FPS=59.83   1% low=46.16   frame time=15.5ms
FPS=59.80   1% low=45.77   frame time=19.5ms
```

The same spike confirmed:

- A `TraceEventSession` can be created at startup and kept alive while providers are toggled later.
- `DxgKrnl` Present event `0xB8` payload fields are available through `TraceEvent.PayloadByName`:
  `hContext`, `hWindow`, `VidPnSourceId`, `FlipInterval`, `Flags`, `ReturnStatus`,
  `hSrcAllocHandle`, `hDstAllocHandle`.
- A process can present on more than one swap chain. For a browser, two chains each ran at ~30 FPS and interleaved to ~60 FPS; a naive per-PID calculator produced a 0.68 ms / 1474 FPS outlier. The plugin therefore tracks per `hSrcAllocHandle`/`hContext` and reports the primary chain.

## 3. How PresentMonService handles anti-cheat

The relevant code is `IntelPresentMon/PresentMonService/RealtimePresentMonSession.cpp`:

- `StartEtwSession()` creates the consumer and calls
  `trace_session_.Start(nullptr, sessionName, false)` — `enableProviders=false`.
  `PMTraceSession::Start` calls `StartTraceW` here.
- `UpdateTracking()` detects active targets and calls `trace_session_.StartProviders()`
  (`EnableTraceEx2`) only when a target is active.
- When all targets stop, `StopProvidersAndResetConsumer()` calls `StopProviders()`
  (`DisableTraceEx2`) but keeps the ETW session alive.

`PresentData/PresentMonTraceSession.cpp` shows the same split:
`StartTraceW` in `Start()`, provider enabling in `EnableProviders()`.

The plugin mirrors this exactly with `TraceEventSession`:

- `EtwSessionHost.Start()` creates the session at plugin startup.
- `SetTarget()` calls `EnableProvider` for DxgKrnl/D3D9.
- `ClearTarget()` calls `DisableProvider` and keeps the session.
- `Dispose()` stops and closes the session.

This is the important anti-cheat property: the kernel session exists before the game starts, so the anti-cheat does not see a new `StartTraceW` after it is running.

## 4. What the standalone core captures

`DxgKrnl` Present (`0xB8`) and `D3D9` Present (`1`) events:

- Present timestamp → CPU frame time / FPS.
- `hWindow`, `hContext`, `hSrcAllocHandle` → swap-chain grouping and window matching.
- `FlipInterval` → sync interval.
- `Flags` → present flags.

Computed metrics:

- FPS over the last second.
- Frame time.
- 1% / 0.1% lows from a 1000-frame per-swap-chain ring buffer.
- Average/min/max FPS.
- Sync interval.
- Graphics API (DirectX vs Direct3D 9).

## 5. What still needs PresentMon's analysis

The raw Present event is not enough for the advanced metrics. PresentMon's
`PresentData/PresentMonTraceConsumer.cpp` correlates many providers/events:

| Metric | Required events / logic |
|---|---|
| GPU busy/wait/time | `Context`, `Device`, `HwQueue`, `DmaPacket`, `QueuePacket`, present/flip correlation |
| Display latency | `Present`, `Flip`, `MMIOFlip`, `VSyncDPC`/`HSyncDPC`, DWM |
| GPU latency | `Present` → GPU work start via queue/DMA events |
| Present mode | Sequence of `PresentHistory`, `Flip`, `MMIOFlip`, `IndependentFlip`, DWM |
| Frame generation | Intel-PresentMon provider or `MMIOFlipMultiPlaneOverlay3` + `FrameType` |
| Input / click-to-photon | Win32k input events + present correlation |
| GPU power/temp/clock/memory | NVAPI/NVML, ADL, IGCL, WMI (`IntelPresentMon/ControlLib/*`) |

Porting `PresentMonTraceConsumer` to C# is a large, error-prone rewrite. The practical path is a **native provider DLL** built from Intel's MIT-licensed `PresentData` and `ControlLib`, with a small C API.

## 6. Proposed native wrapper

```
InfoPanel.FPS.dll (C#)
    P/Invoke
        v
infopanel-presentmon.dll (C++, our wrapper)
    PresentData/PresentMonTraceSession.cpp
    PresentData/PresentMonTraceConsumer.cpp
    ControlLib/NvapiTelemetryProvider.cpp
    ControlLib/NvmlTelemetryProvider.cpp
    ControlLib/AdlTelemetryProvider.cpp
    ControlLib/IgclTelemetryProvider.cpp
    ControlLib/WmiTelemetryProvider.cpp
```

Suggested C API:

```c
int  ipm_initialize(void);                 // create ETW session at startup
int  ipm_start_tracking(uint32_t pid);     // enable providers
int  ipm_stop_tracking(uint32_t pid);      // disable providers
int  ipm_poll(ipm_frame_metrics* out);     // aggregate metrics
int  ipm_poll_telemetry(ipm_telemetry* out);
void ipm_shutdown(void);
```

The wrapper owns `PMTraceSession`/`PMTraceConsumer`, so the anti-cheat lifecycle is identical to the service. It can also link `ControlLib` for vendor telemetry, avoiding a separate process.

### Build considerations

- The repo currently has no C++ build. Add a `native/` project and a GitHub Actions step using the VS 2022 toolchain.
- `PresentData` depends on `CommonUtilities`; `ControlLib` includes vendor headers and dynamically loads vendor DLLs.
- The wrapper must expose a stable, blittable struct and never pass C++ objects across the ABI.
- License: PresentMon is MIT; ship its `LICENSE.txt`.

## 7. Alternative: LibreHardwareMonitor for telemetry

For GPU power/temperature/clock/memory only, `LibreHardwareMonitorLib` could replace `ControlLib`. It is in-process, but some of its paths use a kernel driver. That is a different anti-cheat risk profile than Intel's vendor-API approach. Prefer the vendor APIs used by `ControlLib`.

## 8. Phased plan (all phases implemented)

1. **Standalone core:** in-process ETW, session at startup, provider toggle, per-swap-chain FPS/frame time/1%/0.1%/avg/min/max, sync interval.
2. **Native frame-analysis wrapper:** build `PresentData` into `infopanel-presentmon.dll`; expose every useful `FrameMetrics` field (CPU/GPU/video timing, display/GPU/render/PC/input/instrumented latency, animation, PSO compiles, present mode and metadata).
3. **Telemetry:** link `ControlLib` providers (NVAPI/NVML/ADL/IGCL/WMI) into the wrapper and expose the full capability-gated GPU telemetry set.
4. **Frame generation:** enable the Intel-PresentMon provider and `MMIOFlipMultiPlaneOverlay3` handling in the wrapper. PresentMon 2.6.0 reports Intel XeFG and AMD AFMF; `main` adds AMD FSR FG; NVIDIA DLSS FG is not present in either, so DLSS FG titles report `Not available`. No heuristic is used.
5. **CSV logging:** optional per-frame CSV with every native frame field plus the latest telemetry snapshot.

## 9. .NET SDK and target framework

- `global.json` pins SDK `11.0.100` (`rollForward: latestFeature`).
- The plugin targets `net8.0-windows` because `Libs/InfoPanel.Plugins.dll` targets `.NETCoreApp,Version=v8.0`. Targeting net9/net10 would risk the plugin failing to load in InfoPanel.
- `Microsoft.Diagnostics.Tracing.TraceEvent` 4.0.2 is used; it targets `netstandard2.0` and works on net8.0.

## 10. Risks

- **Anti-cheat:** the startup-session/provider-toggle lifecycle is the best available approach, but it still requires ETW privileges and remains game-dependent. Test with EA AntiCheat, EAC, BattlEye, Vanguard, Ricochet and FACEIT.
- **Native wrapper:** C++ build/ABI maintenance; must keep the wrapper and PresentMon source pinned.
- **Frame generation:** exact labels need PresentMon frame-type events. PresentMon 2.6.0 has no NVIDIA DLSS FG type (and no AMD FSR FG until `main`); DLSS FG titles show `Not available` and the plugin does not guess.
- **Multi-swap-chain apps:** the primary-chain heuristic is correct for games; browsers/overlays need window matching or a manual selection.
- **Telemetry:** vendor APIs vary by GPU/driver; metrics must remain availability-driven.
