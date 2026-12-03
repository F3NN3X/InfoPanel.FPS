# InfoPanel.FPS Plugin

A standalone plugin for the InfoPanel app that displays real-time frame and hardware metrics for fullscreen applications.

**Version:** 1.5.0  
**Author:** F3NN3X

## Overview

InfoPanel.FPS captures frame data in-process and does **not** require the Intel PresentMon service, the PresentMon CLI, or any other external process.

It has two in-process paths:

1. **Native PresentData provider (preferred):** `infopanel-presentmon.dll` is built from Intel's MIT-licensed PresentMon 2.6.0 `PresentData`/`CommonUtilities` code. It exposes the full frame analysis: CPU/GPU busy/wait/time, display/GPU latency, present mode, dropped frames, animation error and frame type.
2. **Managed ETW fallback:** if the native DLL is missing or cannot start, the plugin falls back to its own `TraceEventSession` and reports FPS, frame time and lows.

Both paths create the ETW session once at plugin startup. Providers are enabled only while a target is tracked, mirroring PresentMon 2.5+'s service lifecycle (`StartTraceW` at startup, `EnableTraceEx2` on tracking), which is the fix for games whose anti-cheat blocks a new trace session started after the game launches.

## Features

* **Frame metrics:** displayed FPS, frame time, 1% low, 0.1% low, average/min/max FPS.
* **CPU/GPU timings:** CPU busy/wait, GPU busy/wait/time, GPU latency, display latency.
* **Frame classification:** present mode, display mode, graphics API, sync interval, tearing, dropped frames, animation error.
* **Frame generation:** exact labels when the Intel-PresentMon instrumentation provider reports them (Intel XeFG, AMD AFMF, AMD FSR FG, NVIDIA DLSS). Without provider instrumentation, the plugin reads the game's own Unreal/No Man's Sky settings (`NVIDIA DLSS 2x`, `AMD FSR FG 2x`, etc.), detects loaded FG runtimes (DLSS-G, FSR FG, XeFG), and compares displayed FPS against presented FPS to estimate an active multiplier. `generated fps` shows the estimated generated-frame rate.
* **Upscaler:** reads the selected DLSS/FSR/XeSS mode and quality from game settings (`NVIDIA DLSS (Quality)`, `AMD FSR (Balanced)`, `Intel XeSS (Quality)`), falling back to loaded runtime detection.
* **Per-swap-chain tracking:** a process can have multiple swap chains (browsers, overlays). The plugin keeps a buffer per chain and reports the primary one, avoiding inflated FPS and sub-millisecond outliers.
* **Display information:** window title, resolution, refresh rate and GPU name.
* **Background capture:** monitoring continues while the tracked game keeps running after an alt-tab, and stops when the process exits or a different fullscreen app takes over.
* **Graphics API detail:** `DirectX 12/11/10 (DXGI)`, `Direct3D 9`, `Vulkan` or `OpenGL` where the game's loaded modules can be inspected, falling back to PresentMon's DXGI/D3D9 runtime.
* **Automatic fullscreen detection** and cleanup when the application closes.
* **Existing sensor ids preserved** for dashboard compatibility.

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

`InfoPanel.FPS.dll.ini` sits next to the plugin DLL and is reloaded automatically when the file is saved.

| Key | Default | Meaning |
|---|---|---|
| `ExcludedProcesses` | `chrome,msedge,firefox,brave,opera,vivaldi,discord` | Comma- or semicolon-separated process names (with or without `.exe`). `*` and `?` wildcards are supported. Set it empty to capture every process. |
| `OnlyFullscreen` | `true` | Only capture fullscreen windows. Set to `false` to also capture regular foreground windows. |
| `KeepCapturingInBackground` | `true` | Keep showing data after the game is alt-tabbed but still running. Set to `false` to stop as soon as it loses focus. |
| `KeepTrackedAppWhileRunning` | `true` | Keep the tracked game when another fullscreen app comes to the foreground, as long as the game process is alive. Set to `false` to switch to the new foreground app. |
| `EnableFrameTypeProvider` | `false` | Enable the optional Intel-PresentMon provider for exact frame-generation labels. Leave off for anti-cheat games that block the provider; the displayed-vs-presented estimate still runs. |
| `NoCaptureText` | `Nothing to capture` | Text shown by the `windowtitle` sensor when no game is being captured. Leave empty for a blank title. |

## Sensors

The `FPS` container exposes:

| Id | Unit | Source |
|---|---|---|
| `fps` | FPS | Primary swap-chain FPS over the last second |
| `1% low fps` | FPS | 99th-percentile frame time |
| `0.1% low` | FPS | 99.9th-percentile frame time |
| `current frame time` | ms | Average frame time over the last second |
| `avg-fps`, `min-fps`, `max-fps` | FPS | Session samples |
| `presented fps`, `application fps` | FPS | Same as FPS in the current implementation |
| `displayed fps` | FPS | Actual display changes (`msBetweenDisplayChange`) |
| `generated fps` | FPS | Estimated generated frames per second (displayed minus presented) |
| `upscaler` | text | DLSS / FSR / XeSS mode and quality from game settings |
| `gpu busy`, `gpu wait`, `gpu time` | ms | PresentData |
| `cpu busy`, `cpu wait` | ms | PresentData |
| `display latency`, `gpu latency` | ms | PresentData |
| `animation error` | ms | PresentData |
| `dropped frames` | % | PresentData |
| `gpu utilization` | % | PresentMon ControlLib telemetry |
| `gpu power` | W | PresentMon ControlLib telemetry |
| `gpu temperature` | °C | PresentMon ControlLib telemetry |
| `gpu clock` | MHz | PresentMon ControlLib telemetry |
| `gpu memory used` | MB | PresentMon ControlLib telemetry |
| `present mode`, `display-mode` | text | PresentData |
| `frame generation` | text | PresentData provider or displayed/presented FPS estimate |
| `graphics-api` | text | PresentData runtime + process module scan |
| `sync interval`, `tearing` | text | PresentData |
| `windowtitle` | text | Fullscreen window detection |
| `resolution`, `refreshrate` | text / Hz | Primary display |
| `gpu-name` | text | WMI / PresentData |
| `status` | text | Capture state |

GPU power/temperature/clock/memory and utilization are populated by the native provider when the vendor API exposes them.

## Build

```powershell
./scripts/build-native.ps1
dotnet build InfoPanel.FPS.sln -c Release
```

`build-native.ps1` downloads the pinned PresentMon 2.6.0 source, applies `scripts/patch-presentmon.ps1` (AMD FSR FG/NVIDIA DLSS frame types and optional-provider handling), bootstraps the pinned vcpkg baseline, builds `native/PresentMonData`, and writes `native/bin/Release/infopanel-presentmon.dll`. The plugin project copies that DLL into the release folder when present. If it is absent, the plugin still builds and uses the managed ETW fallback.

The build writes the plugin folder and zip to `InfoPanel.FPS\bin\Release\net8.0-windows\`. The post-build step moves every dependency into `lib\`, leaving only `InfoPanel.FPS.dll` and `PluginInfo.ini` at the plugin root.

## Releasing

1. Bump `<Version>` in `InfoPanel.FPS/InfoPanel.FPS.csproj` and `Version` in `PluginInfo.ini`, and add a `CHANGELOG.md` entry.
2. Commit, then push a tag: `git tag vX.Y.Z && git push origin vX.Y.Z`.

The `Release Build` workflow builds the native provider, builds the plugin with the latest SDK, and publishes the zip as a GitHub release.

## Roadmap

* **Anti-cheat validation:** test EA AntiCheat, EAC, BattlEye, Vanguard, Ricochet and FACEIT.

See `docs/PRESENTMON_STANDALONE.md` for the source-level investigation and phased plan.

## Notes

* **Anti-cheat:** the session-at-startup/provider-toggle lifecycle is the same one PresentMon 2.5+ uses. Compatibility still varies by game and anti-cheat; start InfoPanel before the game.
* **OpenGL/Vulkan:** present events are captured through the DxgKrnl path; D3D9 games use the D3D9 provider.
* **Dependencies:** `Microsoft.Diagnostics.Tracing.TraceEvent` (MIT) plus the bundled native provider built from PresentMon (MIT).
* For detailed version history, see `CHANGELOG.md`.
