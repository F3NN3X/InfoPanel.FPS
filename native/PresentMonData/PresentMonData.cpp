#include "PresentMonData.h"

#include <atomic>
#include <cmath>
#include <cstdint>
#include <deque>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>

#include <windows.h>
#include <evntcons.h>
#include <objbase.h>

#include <PresentData/PresentMonTraceSession.hpp>
#include <PresentData/PresentMonTraceConsumer.hpp>
#include <PresentData/PresentEventEnums.hpp>
#include <CommonUtilities/Qpc.h>
#include <CommonUtilities/mc/MetricsCalculator.h>
#include <CommonUtilities/mc/MetricsTypes.h>
#include <CommonUtilities/mc/UnifiedSwapChain.h>

#include <ControlLib/TelemetryProvider.h>
#include <ControlLib/TelemetryDeviceFingerprint.h>
#include <ControlLib/nvapi/NvapiTelemetryProvider.h>
#include <ControlLib/nvml/NvmlTelemetryProvider.h>
#include <ControlLib/adl/AdlTelemetryProvider.h>
#include <ControlLib/igcl/IgclTelemetryProvider.h>
#include <ControlLib/wmi/WmiTelemetryProvider.h>
#include <Interprocess/source/MetricCapabilities.h>
#include <Interprocess/source/TelemetryMap.h>

// The PresentData logging utility requires the consuming module to provide the default channel.
namespace pmon::util::log
{
    std::shared_ptr<IChannel> GetDefaultChannel() noexcept
    {
        return {};
    }
}

namespace
{
    namespace metrics = pmon::util::metrics;

    struct PendingMetric
    {
        uint32_t processId = 0;
        uint32_t threadId = 0;
        uint32_t appFrameId = 0;
        uint32_t pclFrameId = 0;
        metrics::FrameMetrics metrics;
    };

    std::mutex g_apiMutex;
    std::mutex g_errorMutex;
    std::string g_lastError;

    std::unique_ptr<PMTraceSession> g_traceSession;
    std::unique_ptr<PMTraceConsumer> g_consumer;
    std::thread g_consumerThread;
    std::unique_ptr<pmon::util::QpcConverter> g_qpc;
    std::unordered_map<uint64_t, std::unique_ptr<metrics::UnifiedSwapChain>> g_swapChains;
    std::deque<PendingMetric> g_pendingFrames;

    std::atomic<bool> g_running{ false };
    std::atomic<uint32_t> g_targetPid{ 0 };
    std::atomic<bool> g_trackFrameType{ true };
    std::atomic<bool> g_advancedMode{ false };
    const char* g_providerMode = "not started";

    void SetError(const std::string& message)
    {
        std::lock_guard<std::mutex> lock(g_errorMutex);
        g_lastError = message;
    }

    ipm_frame_metrics ToPublic(const PendingMetric& pending)
    {
        const auto& m = pending.metrics;

        ipm_frame_metrics out{};
        out.process_id = pending.processId;
        out.frame_id = m.frameId;

        out.ms_between_presents = m.msBetweenPresents;
        out.ms_in_present_api = m.msInPresentApi;
        out.ms_cpu_busy = m.msCPUBusy;
        out.ms_cpu_wait = m.msCPUWait;
        out.ms_cpu_time = m.msCPUTime;

        out.ms_gpu_latency = m.msGPULatency;
        out.ms_gpu_busy = m.msGPUBusy;
        out.ms_gpu_wait = m.msGPUWait;
        out.ms_gpu_time = m.msGPUTime;

        out.ms_display_latency = m.msDisplayLatency;
        out.ms_until_displayed = m.msUntilDisplayed;
        out.ms_displayed_time = m.msDisplayedTime;
        out.ms_between_display_change = m.msBetweenDisplayChange;

        out.ms_animation_error = m.msAnimationError;
        out.ms_pc_latency = m.msPcLatency;
        out.ms_click_to_photon_latency = m.msClickToPhotonLatency;

        out.present_mode = static_cast<int32_t>(m.presentMode);
        out.frame_type = static_cast<int32_t>(m.frameType);
        out.sync_interval = m.syncInterval;
        out.present_flags = m.presentFlags;
        out.runtime = static_cast<int32_t>(m.runtime);
        out.allows_tearing = m.allowsTearing ? 1 : 0;

        out.swap_chain_address = m.swapChainAddress;
        out.present_qpc = m.presentStartQpc;
        out.display_qpc = m.screenTimeQpc;

        out.is_displayed = m.screenTimeQpc != 0 ? 1 : 0;
        out.is_dropped = m.isDroppedFrame ? 1 : 0;

        out.time_in_seconds = m.timeInSeconds;
        out.present_start_ms = m.presentStartMs;
        out.cpu_start_ms = m.cpuStartMs;
        out.cpu_start_qpc = m.cpuStartQpc;

        out.ms_until_render_start = m.msUntilRenderStart;
        out.ms_until_render_complete = m.msUntilRenderComplete;
        out.ms_ready_time_to_display_latency = m.msReadyTimeToDisplayLatency;
        out.ms_gpu_duration = m.msGpuDuration;
        out.ms_video_duration = m.msVideoDuration;
        out.ms_video_busy = m.msVideoBusy;

        out.ms_since_input = m.msSinceInput;
        out.ms_all_input_photon_latency = m.msAllInputPhotonLatency;
        out.ms_instrumented_input_time = m.msInstrumentedInputTime;

        out.ms_instrumented_latency = m.msInstrumentedLatency;
        out.ms_instrumented_render_latency = m.msInstrumentedRenderLatency;
        out.ms_instrumented_sleep = m.msInstrumentedSleep;
        out.ms_instrumented_gpu_latency = m.msInstrumentedGpuLatency;
        out.ms_between_sim_starts = m.msBetweenSimStarts;

        out.ms_animation_time = m.msAnimationTime;
        out.ms_flip_delay = m.msFlipDelay;

        out.pso_compile_count = m.psoCompileCount;
        out.ms_pso_compile_time = m.msPsoCompileTime;
        out.pso_compile_busy_percent = m.psoCompileBusyPercent;

        out.present_id = m.presentId;
        out.vidpn_source_id = m.displayId.first;
        out.vidpn_layer_index = m.displayId.second;
        out.thread_id = pending.threadId;
        out.app_frame_id = pending.appFrameId;
        out.pcl_frame_id = pending.pclFrameId;

        return out;
    }

    void DrainPending(ipm_frame_metrics* frames, uint32_t maxFrames, uint32_t* outCount)
    {
        while (!g_pendingFrames.empty() && *outCount < maxFrames)
        {
            frames[*outCount] = ToPublic(g_pendingFrames.front());
            g_pendingFrames.pop_front();
            (*outCount)++;
        }
    }

    struct TelemetryRoute
    {
        pmon::tel::TelemetryProvider* provider = nullptr;
        uint32_t deviceId = 0;
    };

    struct TelemetryState
    {
        std::vector<std::unique_ptr<pmon::tel::TelemetryProvider>> providers;
        std::unordered_map<int, TelemetryRoute> routes;
        ipm_telemetry snapshot{};
    };

    TelemetryState g_telemetry;
    std::mutex g_telemetryMutex;
    std::atomic<bool> g_telemetryRunning{ false };
    std::thread g_telemetryThread;

    double ToDouble(const pmon::tel::TelemetryMetricValue& value)
    {
        if (auto p = std::get_if<double>(&value)) return *p;
        if (auto p = std::get_if<uint32_t>(&value)) return static_cast<double>(*p);
        if (auto p = std::get_if<uint64_t>(&value)) return static_cast<double>(*p);
        if (auto p = std::get_if<int>(&value)) return static_cast<double>(*p);
        if (auto p = std::get_if<bool>(&value)) return *p ? 1.0 : 0.0;
        return 0.0;
    }

    void AddTelemetryProvider(std::unique_ptr<pmon::tel::TelemetryProvider> provider)
    {
        if (!provider)
            return;

        try
        {
            auto caps = provider->GetCaps();
            for (auto& [deviceId, capability] : caps)
            {
                for (int metric : {
                    static_cast<int>(PM_METRIC_GPU_POWER),
                    static_cast<int>(PM_METRIC_GPU_CARD_POWER),
                    static_cast<int>(PM_METRIC_GPU_SUSTAINED_POWER_LIMIT),
                    static_cast<int>(PM_METRIC_GPU_VOLTAGE),
                    static_cast<int>(PM_METRIC_GPU_TEMPERATURE),
                    static_cast<int>(PM_METRIC_GPU_VOLTAGE_REGULATOR_TEMPERATURE),
                    static_cast<int>(PM_METRIC_GPU_FREQUENCY),
                    static_cast<int>(PM_METRIC_GPU_EFFECTIVE_FREQUENCY),
                    static_cast<int>(PM_METRIC_GPU_FAN_SPEED),
                    static_cast<int>(PM_METRIC_GPU_FAN_SPEED_PERCENT),
                    static_cast<int>(PM_METRIC_GPU_UTILIZATION),
                    static_cast<int>(PM_METRIC_GPU_RENDER_COMPUTE_UTILIZATION),
                    static_cast<int>(PM_METRIC_GPU_MEDIA_UTILIZATION),
                    static_cast<int>(PM_METRIC_GPU_POWER_PERCENT),
                    static_cast<int>(PM_METRIC_GPU_TEMPERATURE_PERCENT),
                    static_cast<int>(PM_METRIC_GPU_OVERVOLTAGE_PERCENT),
                    static_cast<int>(PM_METRIC_GPU_MEM_SIZE),
                    static_cast<int>(PM_METRIC_GPU_MEM_USED),
                    static_cast<int>(PM_METRIC_GPU_MEM_UTILIZATION),
                    static_cast<int>(PM_METRIC_GPU_MEM_POWER),
                    static_cast<int>(PM_METRIC_GPU_MEM_VOLTAGE),
                    static_cast<int>(PM_METRIC_GPU_MEM_FREQUENCY),
                    static_cast<int>(PM_METRIC_GPU_MEM_EFFECTIVE_FREQUENCY),
                    static_cast<int>(PM_METRIC_GPU_MEM_EFFECTIVE_BANDWIDTH),
                    static_cast<int>(PM_METRIC_GPU_MEM_TEMPERATURE),
                    static_cast<int>(PM_METRIC_GPU_MEM_MAX_BANDWIDTH),
                    static_cast<int>(PM_METRIC_GPU_MEM_WRITE_BANDWIDTH),
                    static_cast<int>(PM_METRIC_GPU_MEM_READ_BANDWIDTH),
                    static_cast<int>(PM_METRIC_GPU_POWER_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_TEMPERATURE_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_CURRENT_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_VOLTAGE_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_UTILIZATION_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_MEM_POWER_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_MEM_TEMPERATURE_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_MEM_CURRENT_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_MEM_VOLTAGE_LIMITED),
                    static_cast<int>(PM_METRIC_GPU_MEM_UTILIZATION_LIMITED),
                })
                {
                    if (capability.Check(static_cast<PM_METRIC>(metric)) == 0)
                        continue;

                    auto& route = g_telemetry.routes[metric];
                    if (route.provider == nullptr)
                        route = TelemetryRoute{ provider.get(), deviceId };
                }
            }
        }
        catch (...)
        {
            // A provider can fail capability discovery on unsupported hardware.
        }

        g_telemetry.providers.push_back(std::move(provider));
    }

    bool PollMetric(
        const std::unordered_map<int, TelemetryRoute>& routes,
        PM_METRIC metric,
        int64_t requestQpc,
        double& value)
    {
        const auto it = routes.find(static_cast<int>(metric));
        if (it == routes.end() || it->second.provider == nullptr)
            return false;

        try
        {
            value = ToDouble(it->second.provider->PollMetric(it->second.deviceId, metric, 0, requestQpc));
            return true;
        }
        catch (...)
        {
            return false;
        }
    }

    void PollTelemetry()
    {
        if (g_telemetry.routes.empty())
            return;

        const int64_t qpc = pmon::util::GetCurrentTimestamp();
        ipm_telemetry t{};
        bool gpuAvailable = false;

        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_POWER, qpc, t.gpu_power_w);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_CARD_POWER, qpc, t.gpu_card_power_w);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_SUSTAINED_POWER_LIMIT, qpc, t.gpu_power_limit_w);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_VOLTAGE, qpc, t.gpu_voltage_v);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_TEMPERATURE, qpc, t.gpu_temperature_c);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_VOLTAGE_REGULATOR_TEMPERATURE, qpc, t.gpu_vr_temperature_c);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_FREQUENCY, qpc, t.gpu_clock_mhz);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_EFFECTIVE_FREQUENCY, qpc, t.gpu_effective_clock_mhz);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_FAN_SPEED, qpc, t.gpu_fan_rpm);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_FAN_SPEED_PERCENT, qpc, t.gpu_fan_percent);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_UTILIZATION, qpc, t.gpu_utilization_percent);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_RENDER_COMPUTE_UTILIZATION, qpc, t.gpu_render_compute_utilization_percent);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEDIA_UTILIZATION, qpc, t.gpu_media_utilization_percent);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_POWER_PERCENT, qpc, t.gpu_power_percent);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_TEMPERATURE_PERCENT, qpc, t.gpu_temperature_percent);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_OVERVOLTAGE_PERCENT, qpc, t.gpu_overvoltage_percent);

        double memoryUsedBytes = 0.0;
        double memorySizeBytes = 0.0;
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_USED, qpc, memoryUsedBytes))
        {
            t.gpu_memory_used_mb = memoryUsedBytes / (1024.0 * 1024.0);
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_SIZE, qpc, memorySizeBytes))
        {
            t.gpu_memory_size_mb = memorySizeBytes / (1024.0 * 1024.0);
            gpuAvailable = true;
        }

        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_UTILIZATION, qpc, t.gpu_memory_utilization_percent);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_POWER, qpc, t.gpu_memory_power_w);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_VOLTAGE, qpc, t.gpu_memory_voltage_v);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_FREQUENCY, qpc, t.gpu_memory_clock_mhz);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_EFFECTIVE_FREQUENCY, qpc, t.gpu_memory_effective_clock_mhz);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_EFFECTIVE_BANDWIDTH, qpc, t.gpu_memory_effective_bandwidth_gbps);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_TEMPERATURE, qpc, t.gpu_memory_temperature_c);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_MAX_BANDWIDTH, qpc, t.gpu_memory_max_bandwidth_bps);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_WRITE_BANDWIDTH, qpc, t.gpu_memory_write_bandwidth_bps);
        gpuAvailable |= PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_READ_BANDWIDTH, qpc, t.gpu_memory_read_bandwidth_bps);

        double flag = 0.0;
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_POWER_LIMITED, qpc, flag))
        {
            t.gpu_power_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_TEMPERATURE_LIMITED, qpc, flag))
        {
            t.gpu_temperature_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_CURRENT_LIMITED, qpc, flag))
        {
            t.gpu_current_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_VOLTAGE_LIMITED, qpc, flag))
        {
            t.gpu_voltage_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_UTILIZATION_LIMITED, qpc, flag))
        {
            t.gpu_utilization_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_POWER_LIMITED, qpc, flag))
        {
            t.gpu_memory_power_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_TEMPERATURE_LIMITED, qpc, flag))
        {
            t.gpu_memory_temperature_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_CURRENT_LIMITED, qpc, flag))
        {
            t.gpu_memory_current_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_VOLTAGE_LIMITED, qpc, flag))
        {
            t.gpu_memory_voltage_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }
        if (PollMetric(g_telemetry.routes, PM_METRIC_GPU_MEM_UTILIZATION_LIMITED, qpc, flag))
        {
            t.gpu_memory_utilization_limited = flag != 0.0 ? 1 : 0;
            gpuAvailable = true;
        }

        t.gpu_available = gpuAvailable ? 1 : 0;

        std::lock_guard<std::mutex> lock(g_telemetryMutex);
        g_telemetry.snapshot = t;
    }

    void TelemetryThreadMain()
    {
        const HRESULT comResult = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        const bool comInitialized = SUCCEEDED(comResult);

        try { AddTelemetryProvider(std::make_unique<pmon::tel::nvapi::NvapiTelemetryProvider>()); } catch (...) {}
        try { AddTelemetryProvider(std::make_unique<pmon::tel::nvml::NvmlTelemetryProvider>()); } catch (...) {}
        try { AddTelemetryProvider(std::make_unique<pmon::tel::adl::AdlTelemetryProvider>()); } catch (...) {}
        try { AddTelemetryProvider(std::make_unique<pmon::tel::igcl::IgclTelemetryProvider>()); } catch (...) {}
        try { AddTelemetryProvider(std::make_unique<pmon::tel::wmi::WmiTelemetryProvider>()); } catch (...) {}

        while (g_telemetryRunning.load())
        {
            try { PollTelemetry(); } catch (...) {}
            for (int i = 0; i < 10 && g_telemetryRunning.load(); i++)
                Sleep(100);
        }

        g_telemetry.providers.clear();
        g_telemetry.routes.clear();

        if (comInitialized)
            CoUninitialize();
    }
}

extern "C"
{
    int ipm_set_frame_type_enabled(int enabled)
    {
        g_trackFrameType.store(enabled != 0);
        return 0;
    }

    int ipm_set_advanced_mode(int enabled)
    {
        g_advancedMode.store(enabled != 0);
        return 0;
    }

     int ipm_initialize(const wchar_t* sessionName)
    {
        std::lock_guard<std::mutex> lock(g_apiMutex);
        if (g_running.load())
            return 0;

        if (!sessionName || !*sessionName)
        {
            SetError("session name is required");
            return -1;
        }

        try
        {
            g_consumer = std::make_unique<PMTraceConsumer>();
            g_consumer->mFilteredEvents = true;
            g_consumer->mFilteredProcessIds = false;
            g_consumer->mTrackDisplay = true;
            g_consumer->mTrackGPU = true;
            g_consumer->mTrackGPUVideo = g_advancedMode.load();
            g_consumer->mTrackInput = g_advancedMode.load();
            // Match PresentMon's normal provider set. The frame-type provider can be
            // disabled from the plugin configuration when a title blocks it.
            g_consumer->mTrackFrameType = true;
            g_consumer->mTrackAppTiming = g_advancedMode.load();
            g_consumer->mTrackPcLatency = true;
            g_consumer->mTrackD3D12ShaderCompilation = g_advancedMode.load();
            g_consumer->SetProviderToggleMode(true);

            g_traceSession = std::make_unique<PMTraceSession>();
            g_traceSession->mPMConsumer = g_consumer.get();

            auto status = g_traceSession->Start(nullptr, sessionName, false);
            if (status == ERROR_ALREADY_EXISTS)
            {
                StopNamedTraceSession(sessionName);
                status = g_traceSession->Start(nullptr, sessionName, false);
            }

            if (status != ERROR_SUCCESS)
            {
                SetError("PresentMon trace session failed to start: " + std::to_string(status));
                g_traceSession.reset();
                g_consumer.reset();
                return static_cast<int>(status);
            }

            g_traceSession->mPMConsumer->mDeferralTimeLimit =
                static_cast<uint64_t>(g_traceSession->mTimestampFrequency.QuadPart) * 2;

            g_qpc = std::make_unique<pmon::util::QpcConverter>(
                static_cast<uint64_t>(g_traceSession->mTimestampFrequency.QuadPart),
                static_cast<uint64_t>(g_traceSession->mStartTimestamp.QuadPart));

            g_running.store(true);

            g_consumerThread = std::thread([] {
                SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_TIME_CRITICAL);
                ProcessTrace(&g_traceSession->mTraceHandle, 1, nullptr, nullptr);
            });

            g_telemetryRunning.store(true);
            g_telemetryThread = std::thread(TelemetryThreadMain);

            return 0;
        }
        catch (const std::exception& ex)
        {
            SetError(ex.what());
        }
        catch (...)
        {
            SetError("unknown exception during ipm_initialize");
        }

        g_traceSession.reset();
        g_consumer.reset();
        return -1;
    }

     int ipm_start_tracking(uint32_t processId)
    {
        std::lock_guard<std::mutex> lock(g_apiMutex);
        if (!g_running.load() || !g_traceSession)
        {
            SetError("ipm_initialize has not been called");
            return -1;
        }

        g_targetPid.store(processId);
        g_swapChains.clear();
        g_pendingFrames.clear();

        if (g_consumer)
        {
            g_consumer->mTrackFrameType = g_trackFrameType.load();
            g_consumer->mTrackAppTiming = g_advancedMode.load();
            g_consumer->mTrackPcLatency = true;
            g_consumer->mTrackGPUVideo = g_advancedMode.load();
            g_consumer->mTrackInput = g_advancedMode.load();
            g_consumer->mTrackD3D12ShaderCompilation = g_advancedMode.load();
            g_consumer->ResetPresentTrackingData(true);
            g_consumer->SetEventProcessingEnabled(true);
        }

        auto status = g_traceSession->StartProviders();
        if (status == ERROR_SUCCESS)
        {
            g_providerMode = g_advancedMode.load() ? "advanced" : "standard";
        }
        else
        {
            // The Intel-PresentMon / NVIDIA PCL providers are optional. Retry with only
            // the system providers so frame analysis still works on machines without them.
            g_traceSession->StopProviders();

            if (g_consumer)
            {
                g_consumer->mTrackFrameType = false;
                g_consumer->mTrackAppTiming = false;
                g_consumer->mTrackPcLatency = false;
            }

            status = g_traceSession->StartProviders();
            if (status == ERROR_SUCCESS)
                g_providerMode = "core+extended";
        }

        if (status != ERROR_SUCCESS)
        {
            // Input, video-engine and D3D12 shader-compile tracking are optional too.
            // Keep the core present/display/GPU providers when a title or anti-cheat
            // blocks one of these extended providers.
            g_traceSession->StopProviders();

            if (g_consumer)
            {
                g_consumer->mTrackInput = false;
                g_consumer->mTrackGPUVideo = false;
                g_consumer->mTrackD3D12ShaderCompilation = false;
            }

            status = g_traceSession->StartProviders();
            if (status == ERROR_SUCCESS)
                g_providerMode = "core";
        }

        if (status != ERROR_SUCCESS)
        {
            g_providerMode = "failed";
            SetError("failed to enable PresentMon providers: " + std::to_string(status));
            g_targetPid.store(0);
            return static_cast<int>(status);
        }

        return 0;
    }

     int ipm_stop_tracking(uint32_t /*processId*/)
    {
        std::lock_guard<std::mutex> lock(g_apiMutex);
        if (!g_running.load() || !g_traceSession)
            return 0;

        g_targetPid.store(0);
        g_traceSession->StopProviders();

        if (g_consumer)
        {
            g_consumer->SetEventProcessingEnabled(false);
            g_consumer->ResetPresentTrackingData(true);
        }

        g_swapChains.clear();
        g_pendingFrames.clear();
        return 0;
    }

     int ipm_poll(ipm_frame_metrics* frames, uint32_t maxFrames, uint32_t* outCount)
    {
        if (!outCount)
            return -1;

        *outCount = 0;
        if (!frames || maxFrames == 0)
            return 0;

        std::lock_guard<std::mutex> lock(g_apiMutex);
        if (!g_running.load() || !g_consumer || !g_qpc)
            return 0;

        const uint32_t target = g_targetPid.load();
        if (target == 0)
            return 0;

        DrainPending(frames, maxFrames, outCount);

        std::vector<std::shared_ptr<PresentEvent>> presents;
        g_consumer->DequeuePresentEvents(presents);

        for (auto& presentEvent : presents)
        {
            if (!presentEvent || presentEvent->IsLost || presentEvent->PresentFailed)
                continue;
            if (presentEvent->ProcessId != target)
                continue;

            auto frame = metrics::FrameData::CopyFrameData(presentEvent);
            const uint64_t key = frame.swapChainAddress != 0
                ? frame.swapChainAddress
                : presentEvent->Hwnd;

            auto& chain = g_swapChains[key];
            if (!chain)
                chain = std::make_unique<metrics::UnifiedSwapChain>();

            auto ready = chain->Enqueue(std::move(frame), metrics::MetricsVersion::V2);
            for (auto& item : ready)
            {
                auto& present = item.presentPtr ? *item.presentPtr : item.present;
                auto* nextDisplayed = item.nextDisplayedPtr;

                auto computed = metrics::ComputeMetricsForPresent(
                    *g_qpc,
                    present,
                    nextDisplayed,
                    chain->swapChain,
                    metrics::MetricsVersion::V2);

                for (auto& entry : computed)
                    g_pendingFrames.push_back({ presentEvent->ProcessId, presentEvent->ThreadId, presentEvent->AppFrameId, presentEvent->PclFrameId, entry.metrics });
            }
        }

        DrainPending(frames, maxFrames, outCount);

        while (g_pendingFrames.size() > 4096)
            g_pendingFrames.pop_front();

        return 0;
    }

     void ipm_shutdown(void)
    {
        std::lock_guard<std::mutex> lock(g_apiMutex);
        const bool wasRunning = g_running.exchange(false);
        g_targetPid.store(0);

        if (wasRunning && g_traceSession)
            g_traceSession->Stop();

        if (g_consumerThread.joinable())
            g_consumerThread.join();

        g_telemetryRunning.store(false);
        if (g_telemetryThread.joinable())
            g_telemetryThread.join();

        {
            std::lock_guard<std::mutex> telemetryLock(g_telemetryMutex);
            g_telemetry.snapshot = {};
        }

        g_swapChains.clear();
        g_pendingFrames.clear();
        g_qpc.reset();
        g_consumer.reset();
        g_traceSession.reset();
    }

     const char* ipm_last_error(void)
    {
        std::lock_guard<std::mutex> lock(g_errorMutex);
        return g_lastError.c_str();
    }

    int ipm_poll_telemetry(ipm_telemetry* out)
    {
        if (!out)
            return -1;

        std::lock_guard<std::mutex> lock(g_telemetryMutex);
        *out = g_telemetry.snapshot;
        return 0;
    }

    uint32_t ipm_frame_metrics_size(void)
    {
        return static_cast<uint32_t>(sizeof(ipm_frame_metrics));
    }

    uint32_t ipm_telemetry_size(void)
    {
        return static_cast<uint32_t>(sizeof(ipm_telemetry));
    }

    const char* ipm_provider_mode(void)
    {
        return g_providerMode;
    }
}


