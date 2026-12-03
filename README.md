# InfoPanel.FPS Plugin

A plugin for the InfoPanel app that displays real-time frame and hardware metrics for fullscreen applications using Intel's [PresentMon](https://github.com/GameTechDev/PresentMon).

**Version:** 2.0.0

**Author:** F3NN3X

## Overview

InfoPanel.FPS talks directly to the PresentMon API 2 (`PresentMonAPI2.dll`) and bundles PresentMon 2.6.0 (`PresentMonService.exe`). The plugin starts its own private service instance at login, so nothing has to be installed and the ETW session already exists before a game (and its anti-cheat) starts.

Version 2.0.0 replaces the old `PresentMonFps`/TraceEvent dependency, which only counted DxgKrnl present events and did not use Intel PresentMon at all.

![InfoPanel.FPS Screenshot](https://i.imgur.com/VsyjMRh.png)

## Features

* **Frame metrics from PresentMon:** displayed / presented / application FPS, frame time, 1% low and 0.1% low FPS, average / min / max FPS.
* **GPU metrics:** busy / wait / time, display and GPU latency, dropped frames, utilization, power, temperature, clock and memory used.
* **CPU metrics:** utilization, power, temperature and clock (availability depends on the CPU and driver).
* **Frame-generation awareness:** present mode, display mode, graphics API and frame-generation state (XeFG, AFMF, ...).
* **Existing sensors preserved:** `fps`, `1% low fps`, `current frame time`, `windowtitle`, `resolution`, `refreshrate`, `gpu-name`.
* **Automatic fullscreen detection** and cleanup when the application closes.
* **Introspection-driven queries:** the plugin only registers metrics the installed GPU/driver and PresentMon build actually expose.

## Requirements

* InfoPanel (latest version recommended)
* Windows 10/11 x64
* .NET 8 runtime
* InfoPanel should run elevated (or the user must be in the **Performance Log Users** group) so PresentMon can create its ETW session

## Installation

1. Download the latest release from GitHub.
2. Import the ZIP into InfoPanel via **Import Plugin Archive**.
3. The plugin starts its bundled PresentMon service and begins monitoring fullscreen applications.

## Sensors

The `FPS` container exposes the original sensor ids plus these additions:

| Id | Unit | Source |
|---|---|---|
| `fps` | FPS | Displayed FPS |
| `1% low fps` | FPS | 99th-percentile frame time |
| `0.1% low` | FPS | 99.9th-percentile frame time (frame query) |
| `current frame time` | ms | Average frame time |
| `avg-fps`, `min-fps`, `max-fps` | FPS | Session samples |
| `presented fps`, `application fps` | FPS | PresentMon |
| `gpu busy`, `gpu wait`, `gpu time` | ms | PresentMon |
| `cpu busy`, `cpu wait` | ms | PresentMon |
| `display latency`, `gpu latency` | ms | PresentMon |
| `animation error` | ms | PresentMon |
| `dropped frames` | % | PresentMon |
| `gpu utilization` | % | GPU telemetry |
| `gpu power` | W | GPU telemetry |
| `gpu temperature` | °C | GPU telemetry |
| `gpu clock` | MHz | GPU telemetry |
| `gpu memory used` | MB | GPU telemetry |
| `cpu utilization` | % | CPU telemetry |
| `cpu power` | W | CPU telemetry |
| `cpu temperature` | °C | CPU telemetry |
| `cpu clock` | MHz | CPU telemetry |
| `graphics-api`, `present mode`, `display-mode`, `frame generation` | text | PresentMon |
| `sync interval`, `tearing` | text | PresentMon |
| `status` | text | PresentMon service state |

Unavailable metrics stay at `0` or `-`; they are not registered with the service.

## To compile

1. Fetch the pinned PresentMon binaries (2.6.0, SHA-256 verified):
   ```powershell
   ./scripts/fetch-presentmon.ps1
   ```
2. Build:
   ```powershell
   dotnet build InfoPanel.FPS.sln -c Release
   ```

The build writes the plugin folder and zip to `InfoPanel.FPS\bin\Release\net8.0-windows\`.

The PresentMon binaries are not committed. The release workflow runs `scripts/fetch-presentmon.ps1` before building.

## Releasing

1. Bump `<Version>` in `InfoPanel.FPS/InfoPanel.FPS.csproj` and `Version` in `PluginInfo.ini`, and add a `CHANGELOG.md` entry.
2. Commit, then push a tag: `git tag vX.Y.Z && git push origin vX.Y.Z`.

The `Release Build` workflow fetches PresentMon, builds the plugin, checks the tag matches the csproj version, and publishes the zip as a GitHub release.

## Notes

* **Anti-cheat:** PresentMon 2.5+ creates its ETW session at service startup and only enables providers when capture begins. This addresses the `StartTraceW` denial reported in [PresentMon #573](https://github.com/GameTechDev/PresentMon/issues/573). Compatibility still varies by game and anti-cheat; InfoPanel should be started before the game.
* **Bundled version:** PresentMon 2.6.0 (API 3.4). See `InfoPanel.FPS/ThirdParty/PresentMon/VERSION.txt` for the installer hash and upgrade notes.
* **Telemetry:** GPU and CPU metrics depend on the vendor, driver and PresentMon build. CPU temperature/power can require additional platform support and may remain unavailable.
* **Licence:** PresentMon is MIT-licensed; its `LICENSE.txt` ships in `ThirdParty/PresentMon/`.
* For detailed version history, see `CHANGELOG.md`.
