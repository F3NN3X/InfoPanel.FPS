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

#include <PresentData/PresentMonTraceSession.hpp>
#include <PresentData/PresentMonTraceConsumer.hpp>
#include <PresentData/PresentEventEnums.hpp>
#include <CommonUtilities/Qpc.h>
#include <CommonUtilities/mc/MetricsCalculator.h>
#include <CommonUtilities/mc/MetricsTypes.h>
#include <CommonUtilities/mc/UnifiedSwapChain.h>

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
}

extern "C"
{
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
            g_consumer->mTrackGPUVideo = false;
            g_consumer->mTrackInput = false;
            g_consumer->mTrackFrameType = true;
            g_consumer->mTrackAppTiming = true;
            g_consumer->mTrackPcLatency = true;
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
            g_consumer->ResetPresentTrackingData(true);
            g_consumer->SetEventProcessingEnabled(true);
        }

        const auto status = g_traceSession->StartProviders();
        if (status != ERROR_SUCCESS)
        {
            // The Intel-PresentMon / NVIDIA PCL providers are optional. Retry with only the
            // system providers so frame analysis still works on machines without them.
            g_traceSession->StopProviders();

            if (g_consumer)
            {
                g_consumer->mTrackFrameType = false;
                g_consumer->mTrackAppTiming = false;
                g_consumer->mTrackPcLatency = false;
            }

            const auto retryStatus = g_traceSession->StartProviders();
            if (retryStatus != ERROR_SUCCESS)
            {
                SetError("failed to enable PresentMon providers: " + std::to_string(retryStatus));
                g_targetPid.store(0);
                return static_cast<int>(retryStatus);
            }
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
                    g_pendingFrames.push_back({ presentEvent->ProcessId, entry.metrics });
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
}


