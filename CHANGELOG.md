# CHANGELOG

> **InfoPanel compatibility:** 2.0.x requires **InfoPanel 2.0 or newer** (net10.0 plugin SDK). **1.5.0** is the last release for **InfoPanel 1.x**; 2.0.0 cannot load in a 1.x engine.

## v2.0.2-preview.1 (December 4, 2026)

Preview for InfoPanel 2.0.

- **"Currently Capturing" text**
  - The text returned when nothing is captured is now **`No Game`** by default (was `Nothing to capture`).
  - It is fully customizable with `NoCaptureText` in `InfoPanel.FPS.dll.ini`, or from the plugin's settings page in InfoPanel 2.0. Any text works (`No Game`, `Idle`, `Desktop`); an empty value shows a blank title.
  - The change applies live: saving the ini or changing the setting updates the panel without a restart. When a game is captured the sensor shows its window title again, and it returns to `NoCaptureText` when capture stops.
- **Excluded processes**
  - Meld Studio (`meldstudio`) is excluded from capture by default.

## v2.0.1 (Unreleased)

- **Compatibility**
  - Version bumped to 2.0.1. Targets `net10.0-windows` and the 2.0
    `InfoPanel.Plugins` SDK; InfoPanel 1.x users stay on 1.5.0.

- **FPS history**
  - `frametime-history`: a new table with one `ms` column and the primary
    swap chain's last 300 presented frame times, oldest first, from either
    the native PresentData provider or the managed ETW fallback. Studio's
    frame-time graphs and Frame pacing view can now draw every frame from
    either FPS plugin.

## v2.0.0 (Unreleased)

- **Compatibility**
  - **Requires InfoPanel 2.0 or newer.** The plugin targets `net10.0-windows` and the 2.0 `InfoPanel.Plugins` SDK, so InfoPanel 1.x cannot load it. InfoPanel 1.x users stay on 1.5.0.
  - Verified against the InfoPanel `2.0.x` branch at `2.0.0-beta.2` with its plugin loader and simulator.

- **InfoPanel 2.0**
  - Targets `net10.0-windows` against the 2.0 `InfoPanel.Plugins` SDK (net10.0). InfoPanel 2.0 runs plugins in a host process with no UI thread; the plugin loads and runs there unchanged.
  - `PluginInfo.ini` declares `Platforms=windows` and its `Access` lines, so the engine runs the package only on Windows and shows what it reads.
  - Fullscreen changes are now detected by a dedicated WinEvent hook thread that pumps messages. The 2.0 host has no UI message loop, so the old in-thread hook never fired and detection fell back to the one-second poll.
  - Diagnostics use `PluginLog`: lifecycle and warning lines reach the package log (`logs/plugins/InfoPanel.FPS-*.log`) at the engine's log level, and the per-second cast is `Debug`. Standard output, which the host discards, is no longer used. The optional `InfoPanel.FPS-debug.log` remains.
  - Removed the obsolete `ConfigFilePath` override.

- **2.0 plugin API**
  - Settings page (`IPluginConfigurable`) for every option, with persistence. A settings change is applied live and mirrored into `InfoPanel.FPS.dll.ini`, so the page and the file never disagree. `AdvancedMode` and `EnableFrameTypeProvider` still apply at the next start.
  - Actions (`[PluginAction]`, `IPluginActionStates`): *Reload configuration*, *Reset session statistics* (disabled while nothing is captured) and *Open plugin folder*. Resetting statistics keeps the captured process and its frame count.
  - `PluginImage` *Frame Time Graph*: a 480×160 PNG of the last 120 one-second frame-time samples, rendered without a drawing dependency and sent only when the bytes change.
  - `PluginTable` *Frame History*: the last 60 one-second samples with time, FPS, frame time and 1% low.
  - Numbers the plugin can't read are `NaN`, so InfoPanel 2.0 shows `-` instead of a fake `0`: the whole session while idle, and GPU telemetry when the provider returned no snapshot.
  - The WMI GPU lookup runs once in the background and is skipped once PresentMon names the adapter, so start-up no longer blocks on WMI.
- Version bumped to 2.0.0 across the plugin metadata, README and source header.

## v1.5.0 (December 3, 2026)

- **Standalone in-process capture**
  - Removed the `PresentMonFps` NuGet package and its separate TraceEvent capture path.
  - Added `infopanel-presentmon.dll`, a native provider built from Intel PresentMon 2.6.0's `PresentData` and `CommonUtilities`. It embeds the full `FrameMetrics` analysis (CPU/GPU busy/wait/time/duration, video timing, display/GPU/render/PC/input latency, instrumented timings, animation, PSO compiles, present mode, dropped frames, frame type and more) and runs entirely in-process.
  - Added a managed `TraceEventSession` fallback used when the native provider is missing or cannot start.
  - Both paths create the ETW session at plugin startup and enable/disable providers only while tracking, mirroring PresentMon 2.5+'s service lifecycle (`StartTraceW` at startup, `EnableTraceEx2` on tracking) to avoid starting a trace after anti-cheat is running.
  - No PresentMon service, CLI, or other external process is required.
  - The managed/native ABI is guarded at load with exported struct sizes, so a stale `infopanel-presentmon.dll` fails with a clear error instead of corrupting memory.
  - Optional provider tracking (Intel-PresentMon/PCL, input, GPU video, D3D12 shader compiles) is enabled with a three-level fallback; the debug log records `providers=standard`, `providers=advanced`, `core+extended` or `core`.
  - `AdvancedMode` controls the conditional sensor groups and their providers. Standard mode registers 72 sensors; advanced mode registers 86. Changing it requires an InfoPanel restart.
  - A direct in-process NVML supplement fills fields the ControlLib providers miss: fan percent/RPM, board/card power, power percent, 3D/compute utilization, memory effective clock/bandwidth and throttle reasons. GPU voltage, memory power/voltage, per-direction memory bandwidth and memory/VR temperature remain unavailable when the driver's NVML does not expose them.
  - README and the processing docs include a "why some values are zero" table so users can distinguish unavailable metrics from capture failures.

- **Tracking**
  - Sticky capture keeps the tracked game while it is running, even when another fullscreen app is in the foreground.
  - No-frames handover: if the tracked app has produced zero PresentMon frames for three seconds and another fullscreen app is in the foreground, capture switches to that app. This fixes titles such as Battlefield 6 when an editor or launcher had already claimed tracking.
  - A non-blocking transition gate prevents the two monitoring loops from stopping and starting capture at the same time.
  - Background capture keeps data updating while the game is alt-tabbed.

- **Logging**
  - Optional debug log (`DebugLog`, `InfoPanel.FPS-debug.log`) with configuration reloads, native init/start results, provider mode, tracking switches, poll counts and CSV failures.
  - Optional per-frame CSV (`EnableCsvLog`, `CsvLogPath`) with 98 columns: every frame metric plus the latest GPU telemetry snapshot. The path is reloadable and the file is appended with a header for new files.
  - The debug log and CSV are native-provider features; the managed fallback exposes FPS/frame time/lows only.

- **Frame metrics**
  - Per-swap-chain tracking so multi-swap-chain processes (browsers, overlays) do not inflate FPS or produce sub-millisecond outliers.
  - FPS over the last second, application FPS, displayed FPS, frame time, displayed frame time, 1% low, 0.1% low, average/min/max FPS.
  - CPU busy/wait/time, GPU busy/wait/time/duration, video busy/duration, GPU latency, display latency, dropped frames and animation error/time.
  - Latency fields: present API, present-to-display, displayed time, render latency, render-start latency, ready-to-display, PC latency, click-to-photon, all-input-to-photon, instrumented timings, between-simulation-start and flip delay.
  - PSO compile count/time/busy percent from PresentMon's D3D12 shader-compile tracking.
  - Present mode, display mode, graphics API, sync interval, present flags, tearing and frame type.
  - Frame generation labels from the Intel-PresentMon provider (Intel XeFG, AMD AFMF in PresentMon 2.6.0). PresentMon 2.6.0 has no NVIDIA DLSS FG or AMD FSR FG frame type; `main` adds AMD FSR FG but still has no DLSS FG. DLSS FG titles therefore report `Not available` until PresentMon adds it. No config or module guessing is used.
  - PresentMon displayed FPS is exposed separately from presented FPS; application FPS uses PresentMon's CPU frame-time metric.
  - GPU telemetry from PresentMon's `ControlLib` providers (NVAPI/NVML/ADL/IGCL/WMI): power, card power, power limit, voltage, temperature, VR temperature, clock, effective clock, utilization, 3D/compute and media utilization, fan RPM/percent, memory used/total/utilization/temperature/clock/bandwidth, power/temperature/overvoltage percentages and throttle-limit flags, all in the same native DLL.
  - Existing sensor ids preserved; new sensors were appended for every added metric.

- **Build**
  - Added `scripts/build-native.ps1`, which downloads the pinned PresentMon 2.6.0 source, bootstraps a pinned vcpkg baseline and builds the native provider with the VS 2022 C++ toolchain.
  - Added `global.json` pinning the latest .NET SDK (11.0.100) and updated the release workflow to use it and build the native provider.
  - The release workflow verifies the tag, csproj version and `PluginInfo.ini` version, checks that the native DLL is packaged, uploads the project-built ZIP, and extracts the matching changelog section for the GitHub release body.
  - The plugin still targets `net8.0-windows` because `InfoPanel.Plugins.dll` targets .NET 8.
  - Uses `Microsoft.Diagnostics.Tracing.TraceEvent` 4.0.2.
  - README and `docs/PRESENTMON_STANDALONE.md` document every ini setting, sensor id and the CSV format.

- **Known gaps**
  - Optional metrics depend on provider support: PC latency needs NVIDIA PCL, input-to-photon needs input tracking, video busy needs GPU video tracking, PSO compiles need D3D12 shader-compile tracking, and instrumented timings need app instrumentation. Values stay empty when unavailable.
  - GPU telemetry is vendor- and driver-dependent. Direct NVML fills fan percent/RPM, board power, the 3D/compute split, memory effective clock/bandwidth and throttle reasons, but this RTX 5090/driver still does not expose GPU voltage, memory power/voltage, per-direction memory bandwidth or memory/VR temperature through NVML. Those stay zero.
  - Frame generation requires the Intel-PresentMon instrumentation provider. PresentMon 2.6.0 has no NVIDIA DLSS FG frame type, so DLSS FG titles show `Not available` until PresentMon adds it.

## v1.1.2 (October 13, 2025)

- **Improved FPS Display Smoothing**
  - **Smoothed FPS Updates**: FPS values now display averaged results over recent frames instead of instantaneous values
  - **Reduced Erratic Behavior**: Eliminated jumpy FPS readings by calculating rolling averages over up to 120 recent frames
  - **Enhanced Readability**: FPS counter now updates once per second with stable, smoothed values for better user experience
  - **Adaptive Averaging**: Automatically adjusts averaging window based on actual frame rate for optimal smoothing

## v1.1.1 (September 20, 2025)

- **Critical Bug Fix**
  - **Removed Hardcoded File Logging**: Eliminated `C:\temp\fps_plugin_debug.log` file operations that were causing crashes for users without the temp directory
  - **Improved Stability**: Plugin now relies solely on console logging instead of file system operations
  - **Enhanced Compatibility**: Ensures plugin works on all Windows systems regardless of directory permissions or structure

## v1.1.0 (September 19, 2025)

- **Major Architectural Refactoring and Reliability Improvements**
  - **Service-Based Architecture**: Split monolithic 774-line code into dedicated services using C# best practices
    - `PerformanceMonitoringService`: PresentMon integration, frame time calculations, and performance metrics
    - `WindowDetectionService`: Windows API hooks, fullscreen detection, and process validation
    - `SystemInformationService`: GPU detection, monitor information, and system queries
    - `SensorManagementService`: InfoPanel sensor creation, registration, and updates
  - **Dependency Injection Pattern**: Introduced service interfaces for better testability and maintainability
  - **Enhanced Code Organization**: Added proper folder structure (Services/, Models/, Interfaces/, Constants/)
  - **Comprehensive Data Models**: Created structured models for better type safety and data handling

- **Critical Bug Fixes and Reliability Improvements**
  - **Fixed Self-Detection Issue**: Plugin now excludes InfoPanel's own process and system overlays ("DisplayWindow")
  - **Primary Display Filtering**: Only monitors fullscreen applications on the main display, ignoring secondary monitors
  - **Enhanced App Closure Detection**: Implemented dual-detection system combining continuous monitoring and periodic cleanup
  - **Improved State Management**: Simplified monitoring flags to prevent rapid switching between capture states
  - **Process Validation**: Added robust process existence checks and enhanced process filtering
  - **Better Error Handling**: Comprehensive exception handling and logging throughout the application

- **Performance and Stability Enhancements**
  - **Optimized Detection Logic**: Restored original fullscreen detection algorithm with service-based implementation
  - **Reliable Cleanup**: Ensures sensors properly reset to 0 when applications close or lose fullscreen
  - **Enhanced Logging**: Detailed debug output for troubleshooting and monitoring state transitions
  - **Memory Management**: Proper resource cleanup and disposal patterns

## v1.0.18 (September 19, 2025)

- **Initial Refactoring Attempt** (Superseded by v1.1.0)
  - Split monolithic code into dedicated services and modules with proper separation of concerns.
  - Introduced dependency injection pattern with service interfaces for better testability.
  - Created dedicated services for performance monitoring, window detection, system information, and sensor management.
  - Added comprehensive data models and constants for better maintainability.
  - Improved error handling and logging throughout the application.
  - Note: This version had functionality issues that were resolved in v1.1.0.

## v1.0.17 (July 12, 2025)

- **Improved Resolution Display Format**
  - Changed resolution format to include spaces (e.g., "3840 x 2160" instead of "3840x2160") for better readability.
  - Updated all instances of resolution display for consistency.

## v1.0.16 (June 3, 2025)

- **Added GPU Name Sensor**
  - New PluginText sensor displays the name of the system's graphics card in the UI.
  - Added System.Management reference for WMI queries to detect GPU information.
- **Improved Build Configuration**
  - Ensured all dependencies are placed in the root output folder without subdirectories.
  - Added post-build target to automatically move DLLs from subdirectories to the root folder.
  - Fixed dependency management for better plugin compatibility.

## v1.0.15 (May 21, 2025)

- Improved fullscreen detection for multi-monitor setups.
- Used MonitorFromWindow for accurate fullscreen detection on the active monitor.
- Continued reporting primary monitor's resolution and refresh rate for consistency.

## v1.0.14 (May 21, 2025)

- Added Main Display Resolution and Main Display Refresh Rate Sensors
- Added PluginText sensor for main display resolution (e.g., 3840x2160) and PluginSensor for main display refresh rate (e.g., 240Hz).
- Fixed incorrect use of PluginSensor for main display resolution by switching to PluginText.
- Cached monitor info to minimize API calls.
- Modified plugin to always report the primary monitor's default resolution and refresh rate for both fullscreen and non-fullscreen cases, ensuring consistency on multi-monitor systems.
- Fixed sensor update logic to display primary monitor settings when no fullscreen app is detected, preventing 0x0 and 0Hz fallbacks.
- Improved fullscreen detection using MonitorFromWindow to accurately detect fullscreen apps on the active monitor, aligning with InfoPanel developer guide, while maintaining primary monitor reporting.

## v1.0.13 (Mar 22, 2025)

- **Added Window Title Sensor**
  - New sensor displays the title of the current fullscreen app for user-friendly identification.

## v1.0.12 (Mar 10, 2025)

- **Simplified Metrics**
  - Removed frame time variance sensor and related calculations for a leaner plugin.

## v1.0.11 (Feb 27, 2025)

- **Performance and Robustness Enhancements**
  - Reduced string allocations with format strings in logs.
  - Simplified `Initialize` by moving initial PID check to `StartInitialMonitoringAsync`.
  - Optimized `GetActiveFullscreenProcessId` to a synchronous method.
  - Optimized `UpdateLowFpsMetrics` with single-pass min/max/histogram calculation.
  - Enhanced exception logging with full stack traces.
  - Added null safety for `_cts` checks.
  - Implemented finalizer for unmanaged resource cleanup.

## v1.0.10 (Feb 27, 2025)

- **Removed 0.1% Low FPS Calculation**
  - Simplified scope by eliminating 0.1% low metric from UI and calculations.

## v1.0.9 (Feb 24, 2025)

- **Fixed 1% Low Reset on Closure**
  - Ensured immediate `ResetSensorsAndQueue` before cancellation to clear all metrics.
  - Cleared histogram in `ResetSensorsAndQueue` to prevent stale percentiles.
  - Blocked post-cancel updates in `UpdateFrameTimesAndMetrics`.

## v1.0.8 (Feb 24, 2025)

- **Fixed Initial Startup and Reset Delays**
  - Moved event hook setup to `Initialize` for proper timing.
  - Added immediate PID check in `Initialize` for instant startup.
  - Forced immediate sensor reset on cancellation, improving shutdown speed.

## v1.0.7 (Feb 24, 2025)

- **Further Optimizations for Efficiency**
  - Added volatile `_isMonitoring` flag to prevent redundant monitoring attempts.
  - Pre-allocated histogram array in `UpdateLowFpsMetrics` to reduce GC pressure.
  - Initially moved event hook setup to field initializer (reverted in v1.0.8).

## v1.0.6 (Feb 24, 2025)

- **Fixed Monitoring Restart on Focus Regain**
  - Updated event handling to restart `FpsInspector` when the same PID regains focus.
  - Adjusted debounce to ensure re-focus events are caught reliably.

## v1.0.5 (Feb 24, 2025)

- **Optimized Performance and Structure**
  - Debounced event hook re-initializations to 500ms for efficiency.
  - Unified sensor resets into `ResetSensorsAndQueue`.
  - Switched to circular buffer with histogram for O(1) percentile approximations.
  - Streamlined async calls, removed unnecessary `Task.Run`.
  - Replaced `ConcurrentQueue` with circular buffer for memory efficiency.
  - Simplified threading model for updates.
  - Implemented Welford’s running variance algorithm.
  - Simplified retry logic to a single async loop.
  - Streamlined fullscreen detection logic.
  - Simplified PID validation with lightweight checks.

## v1.0.4 (Feb 24, 2025)

- **Added Event Hooks and New Metrics**
  - Introduced `SetWinEventHook` for window detection.
  - Added 0.1% low FPS and variance metrics (0.1% later removed in v1.0.10).
  - Improved fullscreen detection with `DwmGetWindowAttribute`.

## v1.0.3 (Feb 24, 2025)

- **Stabilized Resets, 1% Low FPS, and Update Smoothness**
  - Added PID check in `UpdateAsync` to ensure `FpsInspector` stops on pid == 0.
  - Fixed 1% low FPS calculation sticking, updated per frame.
  - Unified updates via `FpsInspector` with 1s throttling for smoothness.

## v1.0.2 (Feb 22, 2025)

- **Improved Frame Time Update Frequency**
  - Reduced `UpdateInterval` to 200ms from 1s for more frequent updates.

## v1.0.1 (Feb 22, 2025)

- **Enhanced Stability and Consistency**
  - Aligned plugin name in constructor with header (`"InfoPanel.FPS"`) and improved description.
  - Added null check for `FpsInspector` results; resets frame time queue on PID switch.
  - Improved retry logging for exhausted attempts.

## v1.0.0 (Feb 20, 2025)

- **Initial Stable Release**
  - Core features: Detects fullscreen apps, monitors FPS in real-time, calculates frame time and 1% low FPS over 1000 frames.
  - Stability enhancements: Implements 3 retries with 1-second delays for `FpsInspector` errors, 15-second stall detection with restarts.
  - Removed early smoothing attempts due to InfoPanel UI limitations.
