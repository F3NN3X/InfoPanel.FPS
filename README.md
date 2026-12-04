# InfoPanel.FPS Plugin

A standalone plugin for the InfoPanel app that displays real-time frame and hardware metrics for fullscreen applications.

**Version:** 2.0.2-preview.1  
**Author:** F3NN3X

## InfoPanel compatibility

| Plugin version | InfoPanel version | Notes |
|---|---|---|
| **2.0.x** | **2.0 and newer** | Built for the InfoPanel 2.0 plugin SDK on .NET 10. Runs in InfoPanel's plugin host process and uses the 2.0 settings page, actions, image and table APIs. |
| **1.5.0** | **1.x (before 2.0)** | The last release for InfoPanel 1.x. Keep using it on a 1.x engine. |

InfoPanel 2.0 can load 1.x plugins through its compatibility layer, but it cannot be the other way round: **2.0.1 targets `net10.0-windows` and the 2.0 `InfoPanel.Plugins` SDK, so InfoPanel 1.x cannot load it.** The version split is intentional - use 1.5.0 with InfoPanel 1.x and 2.0.1 with InfoPanel 2.0+.

InfoPanel 2.0 is still in development; 2.0.1 is tested against `2.0.x` at `2.0.0-beta.2` with the 2.0 plugin loader and simulator.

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
* `frametime-history`: the primary swap chain's last 300 presented frame
  times, oldest first, in one `ms` table column for Studio's every-frame
  graphs.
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
* Frame type / frame generation from PresentMon: Intel XeFG and AMD AFMF in 2.6.0. PresentMon 2.6.0 does not report NVIDIA DLSS FG or AMD FSR FG; the current `main` branch adds AMD FSR FG but still has no NVIDIA DLSS FG frame type. ARC Raiders or any other DLSS FG title therefore shows `Not available` until PresentMon adds it. The plugin does not guess from configs or module names.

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

All telemetry is capability-gated per vendor provider (NVAPI/NVML/ADL/IGCL/WMI); unsupported values stay at zero. A direct in-process NVML supplement fills fan percent/RPM, board power, the 3D/compute split, memory effective clock/bandwidth and throttle reasons when the ControlLib providers do not.

### Advanced mode

`AdvancedMode=false` (default) exposes the standard 72-sensor set plus the 2.0-only graph and history table. `AdvancedMode=true` adds 14 conditional sensors and enables the matching PresentMon providers: instrumented timings, PSO compiles, input latency, video engine timing and the animation clock. The advanced values depend entirely on the title/driver; see [Why some values are zero](#why-some-values-are-zero). Changing the setting requires an InfoPanel restart.

### Logging

* Optional per-frame CSV with every frame metric plus the current GPU telemetry snapshot.
* Optional debug log (`InfoPanel.FPS-debug.log`, next to the plugin DLL) with tracking decisions, native start results, provider mode and poll counts.
* Lifecycle and warning lines go through the InfoPanel plugin log (`PluginLog`), so they appear in the engine's `logs/plugins/InfoPanel.FPS-*.log` at the engine's log level. Per-second polling detail is logged at `Debug` and stays hidden unless the engine logs at `Debug`.

### InfoPanel 2.0 additions

These use the 2.0 plugin API and are not available in 1.x:

* **Settings page** (`IPluginConfigurable`): every option in [All settings](#all-settings), with automatic persistence. Changes are mirrored to the ini.
* **Actions** (`[PluginAction]`): *Reload configuration*, *Reset session statistics* and *Open plugin folder*, with an action state that disables the reset while nothing is captured.
* **Frame Time Graph** (`PluginImage`): a 480×160 PNG of the last two minutes of frame times, updated once a second. The host sends it only when its bytes change.
* **Frame History** (`PluginTable`): the last 60 one-second samples (time, FPS, frame time, 1% low), newest last.
* **Unavailable numbers**: a sensor with no reading is set to `NaN` and shown as `-` instead of a misleading `0`. This covers the whole session while nothing is captured and GPU telemetry when the provider has no snapshot.
* **Non-blocking adapter lookup**: the WMI GPU query runs once in the background and is skipped entirely once PresentMon reports the adapter name, so plugin start-up never waits on WMI.

## Requirements

* **InfoPanel 2.0 or newer** (the plugin targets the 2.0 plugin SDK on .NET 10). On InfoPanel 1.x, use plugin 1.5.0 instead — see [InfoPanel compatibility](#infopanel-compatibility).
* Windows 10/11 x64
* InfoPanel should run elevated, or the user must be in the **Performance Log Users** group, so ETW sessions can be created

### Build requirements (native provider)

* Visual Studio 2022 with **Desktop development with C++**
* vcpkg (the build script bootstraps the pinned baseline)
* .NET SDK 11 (pinned in `global.json`)

The native DLL links the static C runtime (`/MT`), so end users do not need a Visual C++ redistributable.

## Installation

1. Download the latest 2.0.x release from GitHub. If you are on InfoPanel 1.x, download **1.5.0** instead.
2. Copy the `InfoPanel.FPS` folder into the engine's plugins folder (on Windows `%LOCALAPPDATA%\InfoPanel\v2\plugins\`), or import the ZIP into InfoPanel if it is offered.
3. Restart InfoPanel. The plugin starts its ETW session and begins monitoring fullscreen applications.

In InfoPanel 2.0 every plugin runs in its own host process (`InfoPanel --plugin-host`) with no UI thread. The plugin detects fullscreen changes on its own WinEvent hook thread, and its diagnostics go to the package log (`%LOCALAPPDATA%\InfoPanel\v2\logs\plugins\InfoPanel.FPS-*.log`).

The plugin folder keeps its root minimal: `InfoPanel.FPS.dll`, `PluginInfo.ini` and `InfoPanel.FPS.dll.ini`. All managed dependencies, the native `infopanel-presentmon.dll` and the PresentMon license live in `lib\`.

The plugin works with InfoPanel's stock plugin loader. The main assembly does not expose third-party types in its metadata, so the host can enumerate its types normally; a module initializer then resolves the managed and native dependencies from `lib\` at runtime.

## Configuration

In InfoPanel 2.0 the same options appear on the plugin's settings page. A change there is applied live and written back to `InfoPanel.FPS.dll.ini`, so the settings page and the file always agree. `AdvancedMode` and `EnableFrameTypeProvider` are read when the plugin starts, so they take effect after an InfoPanel restart.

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
| `ExcludedProcesses` | list | `chrome,msedge,firefox,brave,opera,vivaldi,discord,meldstudio` | Process names that are never captured. Separate with `,`, `;` or `\|`. Names may include `.exe` and a path; both are normalized away, and matching is case-insensitive. `*` and `?` wildcards are supported. Set it empty to capture every application. |
| `OnlyFullscreen` | bool | `true` | `true` captures only fullscreen windows. `false` also captures the regular foreground window. |
| `KeepCapturingInBackground` | bool | `true` | `true` keeps updating when the tracked game is alt-tabbed but still running. `false` stops as soon as it loses foreground focus. |
| `KeepTrackedAppWhileRunning` | bool | `true` | `true` keeps the tracked game when another fullscreen app comes to the foreground, as long as the game process is alive. `false` switches to the new foreground app immediately. The no-frames handover still applies when the tracked app has never presented. |
| `EnableFrameTypeProvider` | bool | `true` | Enables the Intel-PresentMon frame-type provider. Set to `false` for a title that blocks it; the frame-type sensor then reports `Not available`. |
| `AdvancedMode` | bool | `false` | `true` exposes the 14 conditional sensors (instrumented timings, PSO compiles, input latency, video engine timing) and enables their PresentMon providers. `false` keeps the standard 72-sensor set. Requires an InfoPanel restart when changed. |
| `EnableCsvLog` | bool | `false` | Writes one CSV row per PresentMon frame. See [CSV logging](#csv-logging). |
| `CsvLogPath` | path | `InfoPanel.FPS-frames.csv` | CSV file name. Relative paths resolve from the plugin folder; absolute paths are used as-is. An empty value uses the default file name. |
| `DebugLog` | bool | `true` | Writes capture diagnostics to `InfoPanel.FPS-debug.log` next to the plugin DLL. See [Debug log](#debug-log). |
| `NoCaptureText` | text | `No Game` | Text returned by the `windowtitle` ("Currently Capturing") sensor when no game is being captured. Any text is allowed (for example `No Game`, `Idle`, `Desktop`); leave empty for a blank title. It applies live, so the panel updates as soon as the ini is saved or the setting changes. |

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

The `FPS` container registers **72 sensors** in the standard set, or **86** with `AdvancedMode=true`. Existing IDs are preserved for dashboard compatibility; new sensors are appended. Rows marked **(advanced)** only exist when `AdvancedMode=true`.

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
| `video busy`, `video duration` **(advanced)** | ms | PresentData with GPU video tracking |

### Latency and frame pacing

| Id | Unit | Source |
|---|---|---|
| `display latency`, `gpu latency` | ms | PresentData |
| `render latency`, `render start latency`, `ready to display` | ms | PresentData |
| `present to display`, `displayed time`, `present api` | ms | PresentData |
| `pc latency` | ms | PresentData (NVIDIA PCL) |
| `click to photon`, `all input photon`, `since input` **(advanced)** | ms | PresentData input tracking when available |
| `instrumented input`, `instrumented latency`, `instrumented render latency`, `instrumented sleep`, `instrumented gpu latency` **(advanced)** | ms | PresentData app timing when available |
| `between simulation start` | ms | PresentData |
| `animation error`, `flip delay` | ms | PresentData |
| `animation time` **(advanced)** | ms | PresentData app timing (session-relative animation clock) |
| `pso compile count` **(advanced)** | count | PresentMon D3D12 shader-compile tracking |
| `pso compile time` **(advanced)** | ms | PresentMon D3D12 shader-compile tracking |
| `pso compile busy` **(advanced)** | % | PresentMon D3D12 shader-compile tracking |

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
| `gpu power`, `gpu card power`, `gpu power limit` | W | PresentMon ControlLib + direct NVML supplement |
| `gpu power percent` | % | Computed from NVML power / enforced limit |
| `gpu voltage` | V | Not exposed by NVML; stays zero |
| `gpu clock`, `gpu effective clock` | MHz | PresentMon ControlLib + NVML SM clock |
| `gpu temperature`, `gpu vr temperature` | °C | PresentMon ControlLib; NVML thermal targets when available |
| `gpu temperature percent` | % | PresentMon ControlLib |
| `gpu utilization`, `gpu render utilization`, `gpu media utilization` | % | PresentMon ControlLib + direct NVML 3D/compute split |
| `gpu fan` | % | Direct NVML fan speed |
| `gpu fan rpm` | RPM | Direct NVML fan RPM |
| `gpu memory used`, `gpu memory total` | MB | PresentMon ControlLib + NVML memory info |
| `gpu memory utilization` | % | PresentMon ControlLib + NVML |
| `gpu memory temperature` | °C | NVML thermal memory target when the driver exposes it |
| `gpu memory power` | W | Not exposed by NVML; stays zero |
| `gpu memory voltage` | V | Not exposed by NVML; stays zero |
| `gpu memory clock`, `gpu memory effective clock` | MHz | PresentMon ControlLib + NVML |
| `gpu memory effective bandwidth`, `gpu memory max bandwidth` | Gbps | Computed from NVML memory clock and bus width |
| `gpu memory write bandwidth`, `gpu memory read bandwidth` | Gbps | Not exposed by NVML; stays zero |
| `gpu overvoltage` | % | PresentMon ControlLib |
| `gpu limit` | text | PresentMon ControlLib + NVML throttle reasons |

### Display and status

| Id | Unit | Source |
|---|---|---|
| `windowtitle` | text | Fullscreen window detection |
| `resolution` | text | Primary display |
| `refreshrate` | Hz | Primary display |
| `gpu-name` | text | PresentData / WMI (background) |
| `status` | text | Capture state |
| `frametime-graph` | image | PNG of the last 120 one-second frame-time samples (2.0 only) |
| `frame-history` | table | Last 60 one-second samples (2.0 only) |

### Why some values are zero

A sensor shows `-` when the plugin has no number at all: nothing is being captured, or the GPU telemetry provider returned no snapshot (for example before the first frame). A sensor shows `0` when PresentMon or the driver supplies a real zero. Steady-state zeros are expected for the following groups:

| Group | Why it is zero | How to get it |
|---|---|---|
| `instrumented input`, `instrumented latency`, `instrumented render latency`, `instrumented sleep`, `instrumented gpu latency`, `animation time` | These need the game to emit Intel-PresentMon **app timing** events. Many titles, including Battlefield 6, do not. | Only the game can supply app timing; `mTrackAppTiming` is already enabled when `AdvancedMode=true`. |
| `pso compile count`, `pso compile time`, `pso compile busy` | Non-zero only while D3D12 is compiling pipeline state objects. Steady-state play after shader warm-up is normally 0. | `AdvancedMode=true`; check a first launch or level load with a cleared shader cache. |
| `click to photon`, `all input photon`, `since input` | Input tracking is enabled, but titles using raw input may not produce the Win32k events PresentMon correlates. No clicks in the selected window also gives 0. | `AdvancedMode=true`; `pc latency` is the useful input-to-display metric when NVIDIA PCL is available. |
| `video busy`, `video duration` | The title is not using GPU video encode/decode engines. | Use a video/streaming workload to populate these. |
| `gpu voltage`, `gpu memory power`, `gpu memory voltage`, `gpu memory write bandwidth`, `gpu memory read bandwidth`, `gpu overvoltage`, `gpu temperature percent` | The public NVML/NVAPI APIs do not expose these on the RTX 5090 driver. | No plugin flag can add them. Some vendor tools use undocumented paths. |
| `gpu memory temperature`, `gpu vr temperature` | NVML on this driver exposes only the GPU thermal sensor; memory/power-supply targets are absent. | Vendor-specific tools may read them, but NVML cannot. |

Direct NVML is used to fill what the ControlLib providers miss: fan percent/RPM, board power/card power, power percent, the 3D/compute split, GPU memory clock/effective clock, computed memory bandwidth and throttle reasons. This does not require an extra process or nvidia-smi.

The `AdvancedMode=false` standard set deliberately omits the 14 conditional sensors listed with **(advanced)** above. `AdvancedMode=true` adds them and enables the matching PresentMon providers; changing it requires an InfoPanel restart.

## Build

```powershell
./scripts/build-native.ps1
dotnet build InfoPanel.FPS/InfoPanel.FPS.csproj -c Release
```

`build-native.ps1` downloads the pinned PresentMon 2.6.0 source, bootstraps the pinned vcpkg baseline, builds `native/PresentMonData`, and writes `native/bin/Release/infopanel-presentmon.dll`. The plugin project copies that DLL into `lib\` when present. If it is absent, the plugin still builds and uses the managed ETW fallback.

The build writes the plugin folder to `InfoPanel.FPS\bin\Release\net10.0-windows\InfoPanel.FPS-v<version>\InfoPanel.FPS\` and creates `InfoPanel.FPS-v<version>.zip` in `InfoPanel.FPS\bin\Release\net10.0-windows\`. The post-build step moves every dependency into `lib\`, leaving only `InfoPanel.FPS.dll`, `PluginInfo.ini` and `InfoPanel.FPS.dll.ini` at the plugin root.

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
* **`providers=standard` or `providers=advanced`:** the selected provider set started. `standard` is the normal mode; `advanced` includes input, GPU video, D3D12 shader-compile and app-timing providers.
* **`providers=core` or `core+extended`:** the title or anti-cheat blocked an optional provider. Core FPS/frame-time data still works; advanced metrics may stay empty.
* **Advanced rows are missing:** set `AdvancedMode=true` and restart InfoPanel. The standard set intentionally omits 14 conditional sensors.
* **Advanced rows show 0:** see [Why some values are zero](#why-some-values-are-zero). The title/driver is not supplying that metric; no plugin flag can create it.
* **Frame Gen says `Not available`:** frame generation is not disabled. PresentMon 2.6.0 has no NVIDIA DLSS FG frame type (and no AMD FSR FG until `main`), so DLSS FG titles such as ARC Raiders are reported as `Not available`. The plugin does not infer it from configs or modules.
* **CSV file is empty:** confirm `EnableCsvLog=true`, confirm the native provider is active, and check the debug log for `CSV log enabled`.
* **Elevation:** if native initialization fails with an access error, run InfoPanel elevated or add the user to **Performance Log Users**.

## Notes

* **Anti-cheat:** the session-at-startup/provider-toggle lifecycle is the same one PresentMon 2.5+ uses. Compatibility still varies by game and anti-cheat; start InfoPanel before the game.
* **Graphics APIs:** present events are captured through the DxgKrnl path; D3D9 games use the D3D9 provider. OpenGL/Vulkan presentations are observed through the same DXGI/DxgKrnl path where the driver uses it.
* **Dependencies:** `Microsoft.Diagnostics.Tracing.TraceEvent` (MIT) plus the bundled native provider built from PresentMon (MIT). The PresentMon license is included in `lib\PresentMon-LICENSE.txt`.
* **Version history:** see `CHANGELOG.md`.
* **Design notes:** see `docs/PRESENTMON_STANDALONE.md`.
