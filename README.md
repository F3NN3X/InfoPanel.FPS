# InfoPanel.FPS Plugin

A standalone plugin for the InfoPanel app that displays real-time frame metrics for fullscreen applications.

**Version:** 2.0.0

**Author:** F3NN3X

## Overview

InfoPanel.FPS captures `DxgKrnl` and `D3D9` Present events directly with ETW, inside the plugin process. It does **not** require the Intel PresentMon service, the PresentMon CLI, or any other external process.

The ETW session is created once when the plugin initialises at login. Providers are only enabled while a target is being tracked, and disabled again when it closes. This mirrors PresentMon 2.5+'s service lifecycle (`StartTraceW` at startup, `EnableTraceEx2` on tracking), which is the fix for games whose anti-cheat blocks a new trace session started after the game launches.

## Features

* **Frame metrics:** displayed FPS, frame time, 1% low, 0.1% low, average/min/max FPS.
* **Per-swap-chain tracking:** a process can have multiple swap chains (browsers, overlays). The plugin keeps a buffer per chain and reports the primary one, avoiding inflated FPS and sub-millisecond outliers.
* **Present data from ETW:** sync interval (`FlipInterval`) and present flags are read from the DxgKrnl Present event.
* **Display information:** window title, resolution, refresh rate and GPU name.
* **Automatic fullscreen detection** and cleanup when the application closes.
* **Existing sensor ids preserved** for dashboard compatibility.

## Requirements

* InfoPanel (latest version recommended)
* Windows 10/11 x64
* .NET 8 runtime
* InfoPanel should run elevated, or the user must be in the **Performance Log Users** group, so ETW sessions can be created

## Installation

1. Download the latest release from GitHub.
2. Import the ZIP into InfoPanel via **Import Plugin Archive**.
3. The plugin creates its ETW session and begins monitoring fullscreen applications.

## Sensors

The `FPS` container exposes:

| Id | Unit | Source |
|---|---|---|
| `fps` | FPS | Primary swap-chain FPS over the last second |
| `1% low fps` | FPS | 99th-percentile frame time |
| `0.1% low` | FPS | 99.9th-percentile frame time |
| `current frame time` | ms | Average frame time over the last second |
| `avg-fps`, `min-fps`, `max-fps` | FPS | Session samples |
| `presented fps`, `application fps` | FPS | Same as FPS in standalone mode |
| `sync interval` | text | `FlipInterval` from the Present event |
| `windowtitle` | text | Fullscreen window detection |
| `resolution`, `refreshrate` | text / Hz | Primary display |
| `gpu-name` | text | WMI |
| `status` | text | ETW session state |

The GPU/CPU telemetry, present-mode, frame-generation, GPU busy/wait/time and latency sensors remain in the UI but are not populated by the standalone core yet. See the roadmap below.

## Build

The repository pins the latest .NET SDK in `global.json` (currently 11.0.100) and targets `net8.0-windows` for InfoPanel compatibility.

```powershell
dotnet build InfoPanel.FPS.sln -c Release
```

The build writes the plugin folder and zip to `InfoPanel.FPS\bin\Release\net8.0-windows\`.

## Releasing

1. Bump `<Version>` in `InfoPanel.FPS/InfoPanel.FPS.csproj` and `Version` in `PluginInfo.ini`, and add a `CHANGELOG.md` entry.
2. Commit, then push a tag: `git tag vX.Y.Z && git push origin vX.Y.Z`.

The `Release Build` workflow builds the plugin with the latest SDK and publishes the zip as a GitHub release.

## Roadmap: advanced metrics without a service

The raw `DxgKrnl` Present event gives timestamps, process/thread ids, `hWindow`, `hContext`, `hSrcAllocHandle`, `FlipInterval` and present flags. It does **not** give GPU busy/wait/time, display/GPU latency, present mode or frame generation; those require PresentMon's correlation of many additional ETW events.

The planned next step is a small native provider DLL built from Intel's MIT-licensed `PresentData` library (and, for telemetry, `ControlLib`), exposed through a C API and P/Invoked by the plugin. That keeps everything in-process while reusing Intel's tested analysis for:

* GPU busy/wait/time and display/GPU latency
* present mode and frame generation
* GPU power/temperature/clock/memory via NVAPI/NVML/ADL/IGCL/WMI

See `docs/PRESENTMON_STANDALONE.md` for the source-level investigation and the phased plan.

## Notes

* **Anti-cheat:** the session-at-startup/provider-toggle lifecycle is the same one PresentMon 2.5+ uses. Compatibility still varies by game and anti-cheat; start InfoPanel before the game.
* **OpenGL/Vulkan:** present events are captured through the DxgKrnl path; D3D9 games use the D3D9 provider.
* **Dependencies:** `Microsoft.Diagnostics.Tracing.TraceEvent` (MIT).
* For detailed version history, see `CHANGELOG.md`.
