using System.Diagnostics;
using InfoPanel.FPS.Native;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Aggregates the per-frame metrics produced by Intel's PresentData analysis into the
    /// one-second view used by the plugin sensors. Frames are grouped per swap chain so a
    /// process with multiple chains reports the primary one.
    /// </summary>
    public sealed class NativeFrameAggregator
    {
        public const int MaxSamples = 1000;
        private const double WindowMs = 1000.0;
        private const double MaxFrameTimeMs = 2000.0;

        public readonly record struct Snapshot
        {
            public double Fps { get; init; }
            public double ApplicationFps { get; init; }
            public double DisplayedFps { get; init; }
            public double FrameTimeMs { get; init; }
            public double DisplayedFrameTimeMs { get; init; }
            public double OnePercentLowFps { get; init; }
            public double ZeroPointOnePercentLowFps { get; init; }

            public double GpuBusyMs { get; init; }
            public double GpuWaitMs { get; init; }
            public double GpuTimeMs { get; init; }
            public double GpuDurationMs { get; init; }
            public double CpuBusyMs { get; init; }
            public double CpuWaitMs { get; init; }
            public double CpuTimeMs { get; init; }
            public double VideoBusyMs { get; init; }
            public double VideoDurationMs { get; init; }

            public double DisplayLatencyMs { get; init; }
            public double GpuLatencyMs { get; init; }
            public double PresentToDisplayLatencyMs { get; init; }
            public double DisplayedTimeMs { get; init; }
            public double RenderLatencyMs { get; init; }
            public double RenderStartLatencyMs { get; init; }
            public double ReadyToDisplayLatencyMs { get; init; }
            public double PresentApiMs { get; init; }

            public double PcLatencyMs { get; init; }
            public double ClickToPhotonLatencyMs { get; init; }
            public double AllInputPhotonLatencyMs { get; init; }
            public double InstrumentedInputTimeMs { get; init; }
            public double InstrumentedLatencyMs { get; init; }
            public double InstrumentedRenderLatencyMs { get; init; }
            public double InstrumentedSleepMs { get; init; }
            public double InstrumentedGpuLatencyMs { get; init; }
            public double BetweenSimulationStartMs { get; init; }

            public double AnimationErrorMs { get; init; }
            public double AnimationTimeMs { get; init; }
            public double FlipDelayMs { get; init; }
            public double SinceInputMs { get; init; }

            public double PsoCompileCount { get; init; }
            public double PsoCompileTimeMs { get; init; }
            public double PsoCompileBusyPercent { get; init; }

            public double DroppedFramesPercent { get; init; }
            public int FrameTimeCount { get; init; }
            public int PresentMode { get; init; }
            public int FrameType { get; init; }
            public int SyncInterval { get; init; }
            public uint PresentFlags { get; init; }
            public int Runtime { get; init; }
            public bool AllowsTearing { get; init; }
            public ulong LastPresentQpc { get; init; }

            /// <summary>The primary chain's last frames, oldest first, for the history table.</summary>
            public double[]? RecentFrameTimes { get; init; }
        }

        private readonly record struct FrameSample
        {
            public double FrameTimeMs { get; init; }
            public double DisplayedFrameTimeMs { get; init; }
            public double GpuBusyMs { get; init; }
            public double GpuWaitMs { get; init; }
            public double GpuTimeMs { get; init; }
            public double GpuDurationMs { get; init; }
            public double CpuBusyMs { get; init; }
            public double CpuWaitMs { get; init; }
            public double CpuTimeMs { get; init; }
            public double VideoBusyMs { get; init; }
            public double VideoDurationMs { get; init; }
            public double DisplayLatencyMs { get; init; }
            public double GpuLatencyMs { get; init; }
            public double PresentToDisplayLatencyMs { get; init; }
            public double DisplayedTimeMs { get; init; }
            public double RenderLatencyMs { get; init; }
            public double RenderStartLatencyMs { get; init; }
            public double ReadyToDisplayLatencyMs { get; init; }
            public double PresentApiMs { get; init; }
            public double PcLatencyMs { get; init; }
            public double ClickToPhotonLatencyMs { get; init; }
            public double AllInputPhotonLatencyMs { get; init; }
            public double InstrumentedInputTimeMs { get; init; }
            public double InstrumentedLatencyMs { get; init; }
            public double InstrumentedRenderLatencyMs { get; init; }
            public double InstrumentedSleepMs { get; init; }
            public double InstrumentedGpuLatencyMs { get; init; }
            public double BetweenSimulationStartMs { get; init; }
            public double AnimationErrorMs { get; init; }
            public double AnimationTimeMs { get; init; }
            public double FlipDelayMs { get; init; }
            public double SinceInputMs { get; init; }
            public double PsoCompileCount { get; init; }
            public double PsoCompileTimeMs { get; init; }
            public double PsoCompileBusyPercent { get; init; }
            public bool Dropped { get; init; }
            public int PresentMode { get; init; }
            public int FrameType { get; init; }
            public int SyncInterval { get; init; }
            public uint PresentFlags { get; init; }
            public int Runtime { get; init; }
            public bool AllowsTearing { get; init; }
        }

        private sealed class ChainState
        {
            public readonly FrameSample[] Samples = new FrameSample[MaxSamples];
            public readonly Queue<ulong> RecentPresents = new();
            public int Index;
            public int Count;
            public ulong LastPresentQpc;
        }

        private readonly Dictionary<ulong, ChainState> _chains = new();
        private readonly double[] _sortedFrameTimes = new double[MaxSamples];

        public void Reset() => _chains.Clear();

        public void Add(in IpmFrameMetrics frame)
        {
            double frameTime = frame.ms_between_presents;
            if (!double.IsFinite(frameTime) || frameTime <= 0 || frameTime > MaxFrameTimeMs)
                return;

            if (!_chains.TryGetValue(frame.swap_chain_address, out var chain))
            {
                chain = new ChainState();
                _chains[frame.swap_chain_address] = chain;
            }

            chain.LastPresentQpc = frame.present_qpc;

            ulong now = frame.present_qpc;
            ulong oneSecond = (ulong)Stopwatch.Frequency;
            while (chain.RecentPresents.Count > 0 && now - chain.RecentPresents.Peek() > oneSecond)
                chain.RecentPresents.Dequeue();
            chain.RecentPresents.Enqueue(now);

            chain.Samples[chain.Index] = new FrameSample
            {
                FrameTimeMs = frameTime,
                DisplayedFrameTimeMs = frame.ms_between_display_change,
                GpuBusyMs = frame.ms_gpu_busy,
                GpuWaitMs = frame.ms_gpu_wait,
                GpuTimeMs = frame.ms_gpu_time,
                GpuDurationMs = frame.ms_gpu_duration,
                CpuBusyMs = frame.ms_cpu_busy,
                CpuWaitMs = frame.ms_cpu_wait,
                CpuTimeMs = frame.ms_cpu_time,
                VideoBusyMs = frame.ms_video_busy,
                VideoDurationMs = frame.ms_video_duration,
                DisplayLatencyMs = frame.ms_display_latency,
                GpuLatencyMs = frame.ms_gpu_latency,
                PresentToDisplayLatencyMs = frame.ms_until_displayed,
                DisplayedTimeMs = frame.ms_displayed_time,
                RenderLatencyMs = frame.ms_until_render_complete,
                RenderStartLatencyMs = frame.ms_until_render_start,
                ReadyToDisplayLatencyMs = frame.ms_ready_time_to_display_latency,
                PresentApiMs = frame.ms_in_present_api,
                PcLatencyMs = frame.ms_pc_latency,
                ClickToPhotonLatencyMs = frame.ms_click_to_photon_latency,
                AllInputPhotonLatencyMs = frame.ms_all_input_photon_latency,
                InstrumentedInputTimeMs = frame.ms_instrumented_input_time,
                InstrumentedLatencyMs = frame.ms_instrumented_latency,
                InstrumentedRenderLatencyMs = frame.ms_instrumented_render_latency,
                InstrumentedSleepMs = frame.ms_instrumented_sleep,
                InstrumentedGpuLatencyMs = frame.ms_instrumented_gpu_latency,
                BetweenSimulationStartMs = frame.ms_between_sim_starts,
                AnimationErrorMs = frame.ms_animation_error,
                AnimationTimeMs = frame.ms_animation_time,
                FlipDelayMs = frame.ms_flip_delay,
                SinceInputMs = frame.ms_since_input,
                PsoCompileCount = frame.pso_compile_count,
                PsoCompileTimeMs = frame.ms_pso_compile_time,
                PsoCompileBusyPercent = frame.pso_compile_busy_percent,
                Dropped = frame.is_dropped != 0,
                PresentMode = frame.present_mode,
                FrameType = frame.frame_type,
                SyncInterval = frame.sync_interval,
                PresentFlags = frame.present_flags,
                Runtime = frame.runtime,
                AllowsTearing = frame.allows_tearing != 0,
            };

            chain.Index = (chain.Index + 1) % MaxSamples;
            if (chain.Count < MaxSamples)
                chain.Count++;
        }

        public Snapshot GetSnapshot()
        {
            TrimRecentPresents();

            var chain = SelectPrimary();
            if (chain == null || chain.Count < 2)
                return default;

            double totalFrameTime = 0;
            int windowFrames = 0;
            double totalDisplayedFrameTime = 0;
            int displayedFrameCount = 0;

            double gpuBusy = 0, gpuWait = 0, gpuTime = 0, gpuDuration = 0;
            double cpuBusy = 0, cpuWait = 0, cpuTime = 0;
            double videoBusy = 0, videoDuration = 0;
            double displayLatency = 0, gpuLatency = 0;
            double presentToDisplay = 0, displayedTime = 0, renderLatency = 0;
            double renderStartLatency = 0, readyToDisplay = 0, presentApi = 0;
            double pcLatency = 0, clickToPhoton = 0, allInputPhoton = 0, instrumentedInput = 0;
            double instrumentedLatency = 0, instrumentedRender = 0, instrumentedSleep = 0;
            double instrumentedGpu = 0, betweenSimStart = 0;
            double animationError = 0, animationTime = 0, flipDelay = 0, sinceInput = 0;
            double psoCount = 0, psoTime = 0, psoBusy = 0;
            int gpuBusyCount = 0, gpuWaitCount = 0, gpuTimeCount = 0, gpuDurationCount = 0;
            int cpuBusyCount = 0, cpuWaitCount = 0, cpuTimeCount = 0;
            int videoBusyCount = 0, videoDurationCount = 0;
            int displayLatencyCount = 0, gpuLatencyCount = 0;
            int presentToDisplayCount = 0, displayedTimeCount = 0, renderLatencyCount = 0;
            int renderStartLatencyCount = 0, readyToDisplayCount = 0, presentApiCount = 0;
            int pcLatencyCount = 0, clickToPhotonCount = 0, allInputPhotonCount = 0, instrumentedInputCount = 0;
            int instrumentedLatencyCount = 0, instrumentedRenderCount = 0, instrumentedSleepCount = 0;
            int instrumentedGpuCount = 0, betweenSimStartCount = 0;
            int animationErrorCount = 0, animationTimeCount = 0, flipDelayCount = 0, sinceInputCount = 0;
            int psoTimeCount = 0, psoBusyCount = 0;
            int dropped = 0;

            for (int i = 1; i <= chain.Count; i++)
            {
                int index = (chain.Index - i + MaxSamples) % MaxSamples;
                var sample = chain.Samples[index];

                totalFrameTime += sample.FrameTimeMs;
                windowFrames++;
                if (double.IsFinite(sample.DisplayedFrameTimeMs) && sample.DisplayedFrameTimeMs > 0)
                {
                    totalDisplayedFrameTime += sample.DisplayedFrameTimeMs;
                    displayedFrameCount++;
                }
                if (sample.Dropped)
                    dropped++;

                gpuBusy += AddFinite(sample.GpuBusyMs, ref gpuBusyCount);
                gpuWait += AddFinite(sample.GpuWaitMs, ref gpuWaitCount);
                gpuTime += AddFinite(sample.GpuTimeMs, ref gpuTimeCount);
                gpuDuration += AddFinite(sample.GpuDurationMs, ref gpuDurationCount);
                cpuBusy += AddFinite(sample.CpuBusyMs, ref cpuBusyCount);
                cpuWait += AddFinite(sample.CpuWaitMs, ref cpuWaitCount);
                cpuTime += AddFinite(sample.CpuTimeMs, ref cpuTimeCount);
                videoBusy += AddFinite(sample.VideoBusyMs, ref videoBusyCount);
                videoDuration += AddFinite(sample.VideoDurationMs, ref videoDurationCount);
                displayLatency += AddFinite(sample.DisplayLatencyMs, ref displayLatencyCount);
                gpuLatency += AddFinite(sample.GpuLatencyMs, ref gpuLatencyCount);
                presentToDisplay += AddFinite(sample.PresentToDisplayLatencyMs, ref presentToDisplayCount);
                displayedTime += AddFinite(sample.DisplayedTimeMs, ref displayedTimeCount);
                renderLatency += AddFinite(sample.RenderLatencyMs, ref renderLatencyCount);
                renderStartLatency += AddFinite(sample.RenderStartLatencyMs, ref renderStartLatencyCount);
                readyToDisplay += AddFinite(sample.ReadyToDisplayLatencyMs, ref readyToDisplayCount);
                presentApi += AddFinite(sample.PresentApiMs, ref presentApiCount);
                pcLatency += AddFinite(sample.PcLatencyMs, ref pcLatencyCount);
                clickToPhoton += AddFinite(sample.ClickToPhotonLatencyMs, ref clickToPhotonCount);
                allInputPhoton += AddFinite(sample.AllInputPhotonLatencyMs, ref allInputPhotonCount);
                instrumentedInput += AddFinite(sample.InstrumentedInputTimeMs, ref instrumentedInputCount);
                instrumentedLatency += AddFinite(sample.InstrumentedLatencyMs, ref instrumentedLatencyCount);
                instrumentedRender += AddFinite(sample.InstrumentedRenderLatencyMs, ref instrumentedRenderCount);
                instrumentedSleep += AddFinite(sample.InstrumentedSleepMs, ref instrumentedSleepCount);
                instrumentedGpu += AddFinite(sample.InstrumentedGpuLatencyMs, ref instrumentedGpuCount);
                betweenSimStart += AddFinite(sample.BetweenSimulationStartMs, ref betweenSimStartCount);
                animationError += AddFinite(sample.AnimationErrorMs, ref animationErrorCount);
                animationTime += AddFinite(sample.AnimationTimeMs, ref animationTimeCount);
                flipDelay += AddFinite(sample.FlipDelayMs, ref flipDelayCount);
                sinceInput += AddFinite(sample.SinceInputMs, ref sinceInputCount);
                psoCount += AddFinite(sample.PsoCompileCount, ref psoTimeCount);
                psoTime += AddFinite(sample.PsoCompileTimeMs, ref psoTimeCount);
                psoBusy += AddFinite(sample.PsoCompileBusyPercent, ref psoBusyCount);

                if (totalFrameTime >= WindowMs)
                    break;
            }

            if (totalFrameTime <= 0 || windowFrames < 2)
                return default;

            double fps = windowFrames / (totalFrameTime / 1000.0);
            double averageFrameTime = totalFrameTime / windowFrames;
            double displayedFps = displayedFrameCount > 0 && totalDisplayedFrameTime > 0
                ? displayedFrameCount / (totalDisplayedFrameTime / 1000.0)
                : 0;
            double averageDisplayedFrameTime = displayedFrameCount > 0
                ? totalDisplayedFrameTime / displayedFrameCount
                : 0;
            double averageCpuTime = Average(cpuTime, cpuTimeCount);
            double applicationFps = averageCpuTime > 0 ? 1000.0 / averageCpuTime : 0;
            double onePercentLow = CalculateLowFps(chain, 0.99);
            double zeroPointOnePercentLow = CalculateLowFps(chain, 0.999);

            int latestIndex = (chain.Index - 1 + MaxSamples) % MaxSamples;
            var latest = chain.Samples[latestIndex];

            return new Snapshot
            {
                Fps = fps,
                ApplicationFps = applicationFps,
                DisplayedFps = displayedFps,
                FrameTimeMs = averageFrameTime,
                DisplayedFrameTimeMs = averageDisplayedFrameTime,
                OnePercentLowFps = onePercentLow,
                ZeroPointOnePercentLowFps = zeroPointOnePercentLow,
                GpuBusyMs = Average(gpuBusy, gpuBusyCount),
                GpuWaitMs = Average(gpuWait, gpuWaitCount),
                GpuTimeMs = Average(gpuTime, gpuTimeCount),
                GpuDurationMs = Average(gpuDuration, gpuDurationCount),
                CpuBusyMs = Average(cpuBusy, cpuBusyCount),
                CpuWaitMs = Average(cpuWait, cpuWaitCount),
                CpuTimeMs = averageCpuTime,
                VideoBusyMs = Average(videoBusy, videoBusyCount),
                VideoDurationMs = Average(videoDuration, videoDurationCount),
                DisplayLatencyMs = Average(displayLatency, displayLatencyCount),
                GpuLatencyMs = Average(gpuLatency, gpuLatencyCount),
                PresentToDisplayLatencyMs = Average(presentToDisplay, presentToDisplayCount),
                DisplayedTimeMs = Average(displayedTime, displayedTimeCount),
                RenderLatencyMs = Average(renderLatency, renderLatencyCount),
                RenderStartLatencyMs = Average(renderStartLatency, renderStartLatencyCount),
                ReadyToDisplayLatencyMs = Average(readyToDisplay, readyToDisplayCount),
                PresentApiMs = Average(presentApi, presentApiCount),
                PcLatencyMs = Average(pcLatency, pcLatencyCount),
                ClickToPhotonLatencyMs = Average(clickToPhoton, clickToPhotonCount),
                AllInputPhotonLatencyMs = Average(allInputPhoton, allInputPhotonCount),
                InstrumentedInputTimeMs = Average(instrumentedInput, instrumentedInputCount),
                InstrumentedLatencyMs = Average(instrumentedLatency, instrumentedLatencyCount),
                InstrumentedRenderLatencyMs = Average(instrumentedRender, instrumentedRenderCount),
                InstrumentedSleepMs = Average(instrumentedSleep, instrumentedSleepCount),
                InstrumentedGpuLatencyMs = Average(instrumentedGpu, instrumentedGpuCount),
                BetweenSimulationStartMs = Average(betweenSimStart, betweenSimStartCount),
                AnimationErrorMs = Average(animationError, animationErrorCount),
                AnimationTimeMs = Average(animationTime, animationTimeCount),
                FlipDelayMs = Average(flipDelay, flipDelayCount),
                SinceInputMs = Average(sinceInput, sinceInputCount),
                PsoCompileCount = psoCount,
                PsoCompileTimeMs = Average(psoTime, psoTimeCount),
                PsoCompileBusyPercent = Average(psoBusy, psoBusyCount),
                DroppedFramesPercent = windowFrames > 0 ? dropped * 100.0 / windowFrames : 0,
                FrameTimeCount = chain.Count,
                PresentMode = latest.PresentMode,
                FrameType = latest.FrameType,
                SyncInterval = latest.SyncInterval,
                PresentFlags = latest.PresentFlags,
                Runtime = latest.Runtime,
                AllowsTearing = latest.AllowsTearing,
                LastPresentQpc = chain.LastPresentQpc,
                RecentFrameTimes = RecentFrameTimes(chain, MaxSamples),
            };
        }

        /// <summary>
        /// The last <paramref name="max"/> frame times of a chain, oldest first.
        /// </summary>
        private static double[] RecentFrameTimes(ChainState chain, int max)
        {
            int count = Math.Min(chain.Count, max);
            if (count <= 0)
                return Array.Empty<double>();

            var times = new double[count];
            int start = (chain.Index - count + MaxSamples) % MaxSamples;
            for (int i = 0; i < count; i++)
                times[i] = chain.Samples[(start + i) % MaxSamples].FrameTimeMs;
            return times;
        }

        private void TrimRecentPresents()
        {
            if (_chains.Count == 0)
                return;

            ulong now = 0;
            foreach (var chain in _chains.Values)
            {
                if (chain.LastPresentQpc > now)
                    now = chain.LastPresentQpc;
            }

            ulong oneSecond = (ulong)Stopwatch.Frequency;
            foreach (var chain in _chains.Values)
            {
                while (chain.RecentPresents.Count > 0
                       && now - chain.RecentPresents.Peek() > oneSecond)
                {
                    chain.RecentPresents.Dequeue();
                }
            }
        }

        private ChainState? SelectPrimary()
        {
            if (_chains.Count == 0)
                return null;

            ChainState? best = null;
            foreach (var chain in _chains.Values)
            {
                if (best == null
                    || chain.RecentPresents.Count > best.RecentPresents.Count
                    || (chain.RecentPresents.Count == best.RecentPresents.Count
                        && chain.LastPresentQpc > best.LastPresentQpc))
                {
                    best = chain;
                }
            }

            return best;
        }

        private double CalculateLowFps(ChainState chain, double percentile)
        {
            if (chain.Count < 10)
                return 0;

            for (int i = 0; i < chain.Count; i++)
                _sortedFrameTimes[i] = chain.Samples[i].FrameTimeMs;

            Array.Sort(_sortedFrameTimes, 0, chain.Count);

            int index = (int)(chain.Count * percentile);
            index = Math.Clamp(index, 0, chain.Count - 1);
            double worst = _sortedFrameTimes[index];
            return worst > 0 ? 1000.0 / worst : 0;
        }

        private static double AddFinite(double value, ref int count)
        {
            if (!double.IsFinite(value) || value < 0)
                return 0;

            count++;
            return value;
        }

        private static double Average(double sum, int count)
            => count > 0 ? sum / count : 0;
    }
}
