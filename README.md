# InfoPanel.FPS Plugin

A standalone plugin for the InfoPanel app that displays real-time frame and hardware metrics for fullscreen applications.

**Version:** 1.5.0  
**Author:** F3NN3X

## Overview

InfoPanel.FPS captures frame data in-process and does **not** require the Intel PresentMon service, the PresentMon CLI, or any other external process.

It has two in-process paths:

1. **Native PresentData provider (preferred):** `infopanel-presentmon.dll` is built from Intel's MIT-licensed PresentMon 2.6.0 `PresentData`/`CommonUtilities` code. It exposes the full `FrameMetrics` set: CPU/GPU busy/wait/time/duration, video busy/duration, display/GPU/render latency, PC and input latency, instrumented timings, animation error/time, PSO compiles, present mode/flags, dropped frames, frame type and more.
2. **Managed ETW fallback:** if the native DLL is missing or cannot start, the plugin falls back to its own `TraceEventSession` and reports FPS, frame time and lows only. The extended metrics and CSV logging require the native provider.

Both paths create the ETW session once at plugin startup. Providers are enabled only while a target is tracked, mirroring PresentMon 2.5+'s service lifecycle (`StartTraceW` at startup, `EnableTraceEx2` on tracking), which is the fix for games whose anti-cheat blocks a new trace session started after the game launches.

## Features

### Capture and tracking

* **Automatic fullscreen detection** and cleanup when the application closes.
* **Sticky tracking:** the tracked game is kept when another fullscreen app comes to the foreground, as long as the game process is alive.
* **No-frames handover:** if the tracked app produces no PresentMon frames for three seconds and another fullscreen app is in the foreground, capture switches to that app. This prevents a launcher or editor window from holding tracking forever.
* **Background capture:** data keeps updating while the game is alt-tabbed but still running.
* **ETW provider fallback:** the full PresentMon provider set is tried first, then a core set with input/video/D3D12 tracking disabled, then a core-only set. The debug log records which set was enabled.
* **Per-swap-chain tracking:** a process can have multiple swap chains (browsers, overlays). The plugin keeps a buffer per chain and reports the primary one, avoiding inflated FPS and sub-millisecond outliers.
* **ABI guard:** the managed layer checks the native struct sizes at load and refuses a mismatched DLL instead of misreading memory.

### Frame metrics

* FPS, presented FPS, displayed FPS and application FPS.
* Frame time, displayed frame time, 1% low, 0.1% low, average/min/max FPS.
* Dropped frames and animation error/time.
* CPU busy/wait/time, GPU busy/wait/time/duration and video busy/duration.

### Latency and frame pacing

* Present API time, present-to-display, displayed time.
* Display latency, GPU latency, render latency, render-start latency, ready-to-display.
* PC latency (NVIDIA PCL), click-to-photon, all-input-to-photon, since-input.
* Instrumented input, latency, render latency, sleep and GPU latency when the title provides app timing.
* Between-simulation-start and flip delay.
* PSO compile count/time/busy percent from PresentMon's D3D12 shader-compile tracking.

### Classification

* Present mode, display mode, graphics API, sync interval, present flags, tearing.
* Frame type / frame generation from PresentMon: Intel XeFG and AMD AFMF in 2.6.0. Without the Intel-PresentMon provider the type is `Not available`; no config or module guessing is used. AMD FSR FG and NVIDIA DLSS frame types require a newer PresentMon source.

### GPU telemetry

* Power, card power, power limit, power percent.
* Voltage, core clock, effective clock.
* Temperature, VR temperature, temperature percent.
* Utilization, 3D/compute utilization, media utilization.
* Fan RPM and fan percent.
* Memory used/total, memory utilization, memory temperature.
* Memory clock, effective clock, effective/max/write/read bandwidth.
* Memory power and voltage.
* Overvoltage percent and every throttle-limit flag (combined into a text sensor).

All telemetry is capability-gated per vendor provider (NVAPI/NVML/ADL/IGCL/WMI); unsupported values stay at zero.

### Logging

* Optional per-frame CSV with every frame metric plus the current GPU telemetry snapshot.
* Optional debug log with tracking decisions, native start results, provider mode and poll counts.

## Requirements

* InfoPanel (latest version recommended)
* Windows 10/11 x64
* .NET 8 runtime
* InfoPanel should run elevated, or the user must be in the **Performance Log Users** group, so ETW sessions can be created

### Build requirements (native provider)

* Visual Studio 2022 with **Desktop development with C++**
* vcpkg (the build script bootstraps the pinned baseline)
* .NET SDK 11 (pinned in `global.json`)

The native DLL links the static C runtime (`/MT`), so end users do not need a Visual C++ redistributable.

## Installation

1. Download the latest release from GitHub.
2. Import the ZIP into InfoPanel via **Import Plugin Archive**.
3. The plugin starts its ETW session and begins monitoring fullscreen applications.

The plugin folder keeps its root minimal: `InfoPanel.FPS.dll`, `PluginInfo.ini` and `InfoPanel.FPS.dll.ini`. All managed dependencies, the native `infopanel-presentmon.dll` and the PresentMon license live in `lib\`.

The plugin works with InfoPanel's stock plugin loader. The main assembly does not expose third-party types in its metadata, so the host can enumerate its types normally; a module initializer then resolves the managed and native dependencies from `lib\` at runtime.

## Configuration

`InfoPanel.FPS.dll.ini` sits next to the plugin DLL and is reloaded automatically when the file is saved. The INI reader is intentionally simple:

* Keys are case-insensitive.
* Section headers such as `[FPS Plugin]` are accepted but ignored.
* Comments start with `#` or `;` at the beginning of a line. There are no inline comments.
* Values are trimmed. Boolean values accept `true/1/yes/on` and `false/0/no/off`.
* Missing keys use the defaults below.
* A malformed or missing file falls back to the defaults.

### All settings

| Key | Type | Default | Meaning |
|---|---|---|---|
| `ExcludedProcesses` | list | `chrome,msedge,firefox,brave,opera,vivaldi,discord` | Process names that are never captured. Separate with `,`, `;` or `\|`. Names may include `.exe` and a path; both are normalized away, and matching is case-insensitive. `*` and `?` wildcards are supported. Set it empty to capture every application. |
| `OnlyFullscreen` | bool | `true` | `true` captures only fullscreen windows. `false` also captures the regular foreground window. |
| `KeepCapturingInBackground` | bool | `true` | `true` keeps updating when the tracked game is alt-tabbed but still running. `false` stops as soon as it loses foreground focus. |
| `KeepTrackedAppWhileRunning` | bool | `true` | `true` keeps the tracked game when another fullscreen app comes to the foreground, as long as the game process is alive. `false` switches to the new foreground app immediately. The no-frames handover still applies when the tracked app has never presented. |
| `EnableFrameTypeProvider` | bool | `true` | Enables the Intel-PresentMon frame-type provider. Set to `false` for a title that blocks it; the frame-type sensor then reports `Not available`. |
| `EnableCsvLog` | bool | `false` | Writes one CSV row per PresentMon frame. See [CSV logging](#csv-logging). |
| `CsvLogPath` | path | `InfoPanel.FPS-frames.csv` | CSV file name. Relative paths resolve from the plugin folder; absolute paths are used as-is. An empty value uses the default file name. |
| `DebugLog` | bool | `true` | Writes capture diagnostics to `InfoPanel.FPS-debug.log` next to the plugin DLL. See [Debug log](#debug-log). |
| `NoCaptureText` | text | `Nothing to capture` | Text shown by the `windowtitle` sensor when no game is being captured. Leave empty for a blank title. |

### CSV logging

Enable it with:

```ini
EnableCsvLog=true
CsvLogPath=InfoPanel.FPS-frames.csv
```

* One row is written per PresentMon frame, from the native provider.
* Each row has 98 columns: every frame field carried by the native bridge plus the latest GPU telemetry snapshot.
* The header is written only when the file is new or empty. The file is appended, so delete or rename it when you want a fresh capture.
* The writer flushes about once per second and every 256 rows.
* Telemetry columns repeat the most recent 1 Hz snapshot; they are not sampled per frame.
* Relative paths resolve from the plugin folder, which may be under `C:\ProgramData\InfoPanel\plugins\InfoPanel.FPS`.
* CSV logging is unavailable on the managed ETW fallback because that path does not expose per-frame PresentMon metrics.
* The file can grow quickly at high frame rates. A busy 60 FPS session produces roughly 60 rows per second.
* The file is opened with share-read/write/delete, so tools can read it while capture is running.

### Debug log

`DebugLog=true` appends to `InfoPanel.FPS-debug.log` next to the plugin DLL. It records:

* plugin load and the active configuration,
* native initialize/start results and the enabled provider set (`full`, `core+extended` or `core`),
* every tracking start/stop and PID switch,
* the no-frames handover when it happens,
* `Poll: pid=..., frames=..., fps=..., displayed=...` every five seconds,
* CSV open/write failures.

The log is useful when a game produces no data: verify that the target window was detected, that `Native start result` has `rc=0`, and whether `Poll` reports frames.

## Sensors

The `FPS` container registers 86 sensors. Existing IDs are preserved for dashboard compatibility; new sensors are appended.

### Frame rate and frame time

| Id | Unit | Source |
|---|---|---|
| `fps` | FPS | Primary swap-chain FPS over the last second |
| `presented fps` | FPS | Frames presented per second (`msBetweenPresents`) |
| `displayed fps` | FPS | Frames displayed per second (`msBetweenDisplayChange`) |
| `app fps` | FPS | Application FPS from PresentMon's CPU frame time |
| `1% low fps` | FPS | 99th-percentile frame time |
| `0.1% low` | FPS | 99.9th-percentile frame time |
| `avg-fps`, `min-fps`, `max-fps` | FPS | Session samples |
| `current frame time` | ms | Average presented frame time over the last second |
| `displayed frame time` | ms | Average time a displayed frame stayed on screen |
| `dropped frames` | % | Dropped presents over the window |

### CPU, GPU and video timing

| Id | Unit | Source |
|---|---|---|
| `cpu busy`, `cpu wait`, `cpu time` | ms | PresentData |
| `gpu busy`, `gpu wait`, `gpu time`, `gpu duration` | ms | PresentData |
| `video busy`, `video duration` | ms | PresentData with GPU video tracking |

### Latency and frame pacing

| Id | Unit | Source |
|---|---|---|
| `display latency`, `gpu latency` | ms | PresentData |
| `render latency`, `render start latency`, `ready to display` | ms | PresentData |
| `present to display`, `displayed time`, `present api` | ms | PresentData |
| `pc latency`, `click to photon`, `all input photon`, `since input` | ms | PresentData (NVIDIA PCL / input tracking when available) |
| `instrumented input`, `instrumented latency`, `instrumented render latency`, `instrumented sleep`, `instrumented gpu latency`, `between simulation start` | ms | PresentData app timing when available |
| `animation error`, `animation time`, `flip delay` | ms | PresentData |
| `pso compile count` | count | PresentMon D3D12 shader-compile tracking |
| `pso compile time` | ms | PresentMon D3D12 shader-compile tracking |
| `pso compile busy` | % | PresentMon D3D12 shader-compile tracking |

### Classification

| Id | Unit | Source |
|---|---|---|
| `present mode`, `display-mode` | text | PresentData |
| `frame generation` | text | PresentData frame type (Intel-PresentMon provider) |
| `graphics-api` | text | PresentData runtime (DXGI / D3D9) |
| `sync interval`, `tearing`, `present flags` | text | PresentData |

### GPU telemetry

| Id | Unit | Source |
|---|---|---|
| `gpu power`, `gpu card power`, `gpu power limit` | W | PresentMon ControlLib telemetry |
| `gpu power percent` | % | PresentMon ControlLib telemetry |
| `gpu voltage` | V | PresentMon ControlLib telemetry |
| `gpu clock`, `gpu effective clock` | MHz | PresentMon ControlLib telemetry |
| `gpu temperature`, `gpu vr temperature` | °C | PresentMon ControlLib telemetry |
| `gpu temperature percent` | % | PresentMon ControlLib telemetry |
| `gpu utilization`, `gpu render utilization`, `gpu media utilization` | % | PresentMon ControlLib telemetry |
| `gpu fan` | % | PresentMon ControlLib telemetry |
| `gpu fan rpm` | RPM | PresentMon ControlLib telemetry |
| `gpu memory used`, `gpu memory total` | MB | PresentMon ControlLib telemetry |
| `gpu memory utilization` | % | PresentMon ControlLib telemetry |
| `gpu memory temperature` | °C | PresentMon ControlLib telemetry |
| `gpu memory power` | W | PresentMon ControlLib telemetry |
| `gpu memory voltage` | V | PresentMon ControlLib telemetry |
| `gpu memory clock`, `gpu memory effective clock` | MHz | PresentMon ControlLib telemetry |
| `gpu memory effective bandwidth`, `gpu memory max bandwidth` | Gbps | PresentMon ControlLib telemetry |
| `gpu memory write bandwidth`, `gpu memory read bandwidth` | Gbps | PresentMon ControlLib telemetry |
| `gpu overvoltage` | % | PresentMon ControlLib telemetry |
| `gpu limit` | text | PresentMon ControlLib throttle-limit flags |

### Display and status

| Id | Unit | Source |
|---|---|---|
| `windowtitle` | text | Fullscreen window detection |
| `resolution` | text | Primary display |
| `refreshrate` | Hz | Primary display |
| `gpu-name` | text | WMI / PresentData |
| `status` | text | Capture state |

Optional PresentMon fields (PC latency, input-to-photon, instrumented timings, video busy, PSO compiles) stay empty until the title and provider supply them. Unsupported GPU telemetry stays at zero. On NVIDIA, for example, voltage, card power, VR/memory temperature, fan percent, the 3D/media split and throttle flags are not exposed by the driver APIs and remain zero.

## Build

```powershell
./scripts/build-native.ps1
dotnet build InfoPanel.FPS/InfoPanel.FPS.csproj -c Release
```

`build-native.ps1` downloads the pinned PresentMon 2.6.0 source, bootstraps the pinned vcpkg baseline, builds `native/PresentMonData`, and writes `native/bin/Release/infopanel-presentmon.dll`. The plugin project copies that DLL into `lib\` when present. If it is absent, the plugin still builds and uses the managed ETW fallback.

The build writes the plugin folder to `InfoPanel.FPS\bin\Release\net8.0-windows\InfoPanel.FPS-v<version>\InfoPanel.FPS\` and creates `InfoPanel.FPS-v<version>.zip` in `InfoPanel.FPS\bin\Release\net8.0-windows\`. The post-build step moves every dependency into `lib\`, leaving only `InfoPanel.FPS.dll`, `PluginInfo.ini` and `InfoPanel.FPS.dll.ini` at the plugin root.

## Releasing

1. Bump `<Version>` in `InfoPanel.FPS/InfoPanel.FPS.csproj` and `Version` in `InfoPanel.FPS/PluginInfo.ini`.
2. Add a `CHANGELOG.md` entry for the same version.
3. Commit, then push a tag: `git tag vX.Y.Z && git push origin vX.Y.Z`.

The `Release Build` workflow (`.github/workflows/release.yml`):

* builds the native PresentMon provider on `windows-latest`,
* restores and builds the plugin with the pinned .NET SDK,
* verifies that the tag, csproj version and `PluginInfo.ini` version match,
* verifies that the native DLL and the main plugin files are present in the packaged output,
* uploads the project-built ZIP as a workflow artifact,
* extracts the matching `CHANGELOG.md` section and publishes it as the GitHub release body.

Manual `workflow_dispatch` runs build and upload the artifact without creating a release.

## Troubleshooting

* **No data for a game:** open `InfoPanel.FPS-debug.log`. Check that `Target window:` appears, that `Native start result` has `rc=0`, and whether `Poll` reports non-zero `frames`.
* **`providers=core` or `core+extended`:** the title or anti-cheat blocked an optional provider. Core FPS/frame-time data still works; PC latency, input-to-photon, video busy or PSO metrics may stay empty.
* **CSV file is empty:** confirm `EnableCsvLog=true`, confirm the native provider is active, and check the debug log for `CSV log enabled`.
* **Elevation:** if native initialization fails with an access error, run InfoPanel elevated or add the user to **Performance Log Users**.

## Notes

* **Anti-cheat:** the session-at-startup/provider-toggle lifecycle is the same one PresentMon 2.5+ uses. Compatibility still varies by game and anti-cheat; start InfoPanel before the game.
* **Graphics APIs:** present events are captured through the DxgKrnl path; D3D9 games use the D3D9 provider. OpenGL/Vulkan presentations are observed through the same DXGI/DxgKrnl path where the driver uses it.
* **Dependencies:** `Microsoft.Diagnostics.Tracing.TraceEvent` (MIT) plus the bundled native provider built from PresentMon (MIT). The PresentMon license is included in `lib\PresentMon-LICENSE.txt`.
* **Version history:** see `CHANGELOG.md`.
* **Design notes:** see `docs/PRESENTMON_STANDALONE.md`.
