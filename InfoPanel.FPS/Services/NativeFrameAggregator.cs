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

        public readonly record struct Snapshot(
            double Fps,
            double DisplayedFps,
            double FrameTimeMs,
            double OnePercentLowFps,
            double ZeroPointOnePercentLowFps,
            double GpuBusyMs,
            double GpuWaitMs,
            double GpuTimeMs,
            double CpuBusyMs,
            double CpuWaitMs,
            double DisplayLatencyMs,
            double GpuLatencyMs,
            double AnimationErrorMs,
            double PcLatencyMs,
            double DroppedFramesPercent,
            int FrameTimeCount,
            int PresentMode,
            int FrameType,
            int SyncInterval,
            uint PresentFlags,
            int Runtime,
            bool AllowsTearing,
            ulong LastPresentQpc);

        private readonly record struct FrameSample(
            double FrameTimeMs,
            double DisplayedFrameTimeMs,
            double GpuBusyMs,
            double GpuWaitMs,
            double GpuTimeMs,
            double CpuBusyMs,
            double CpuWaitMs,
            double DisplayLatencyMs,
            double GpuLatencyMs,
            double AnimationErrorMs,
            double PcLatencyMs,
            bool Dropped,
            int PresentMode,
            int FrameType,
            int SyncInterval,
            uint PresentFlags,
            int Runtime,
            bool AllowsTearing);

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

            chain.Samples[chain.Index] = new FrameSample(
                frameTime,
                frame.ms_between_display_change,
                frame.ms_gpu_busy,
                frame.ms_gpu_wait,
                frame.ms_gpu_time,
                frame.ms_cpu_busy,
                frame.ms_cpu_wait,
                frame.ms_display_latency,
                frame.ms_gpu_latency,
                frame.ms_animation_error,
                frame.ms_pc_latency,
                frame.is_dropped != 0,
                frame.present_mode,
                frame.frame_type,
                frame.sync_interval,
                frame.present_flags,
                frame.runtime,
                frame.allows_tearing != 0);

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

            double gpuBusy = 0, gpuWait = 0, gpuTime = 0;
            double cpuBusy = 0, cpuWait = 0;
            double displayLatency = 0, gpuLatency = 0;
            double animationError = 0, pcLatency = 0;
            int gpuBusyCount = 0, gpuWaitCount = 0, gpuTimeCount = 0;
            int cpuBusyCount = 0, cpuWaitCount = 0;
            int displayLatencyCount = 0, gpuLatencyCount = 0;
            int animationErrorCount = 0, pcLatencyCount = 0;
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
                cpuBusy += AddFinite(sample.CpuBusyMs, ref cpuBusyCount);
                cpuWait += AddFinite(sample.CpuWaitMs, ref cpuWaitCount);
                displayLatency += AddFinite(sample.DisplayLatencyMs, ref displayLatencyCount);
                gpuLatency += AddFinite(sample.GpuLatencyMs, ref gpuLatencyCount);
                animationError += AddFinite(sample.AnimationErrorMs, ref animationErrorCount);
                pcLatency += AddFinite(sample.PcLatencyMs, ref pcLatencyCount);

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
            double onePercentLow = CalculateLowFps(chain, 0.99);
            double zeroPointOnePercentLow = CalculateLowFps(chain, 0.999);

            int latestIndex = (chain.Index - 1 + MaxSamples) % MaxSamples;
            var latest = chain.Samples[latestIndex];

            return new Snapshot(
                fps,
                displayedFps,
                averageFrameTime,
                onePercentLow,
                zeroPointOnePercentLow,
                Average(gpuBusy, gpuBusyCount),
                Average(gpuWait, gpuWaitCount),
                Average(gpuTime, gpuTimeCount),
                Average(cpuBusy, cpuBusyCount),
                Average(cpuWait, cpuWaitCount),
                Average(displayLatency, displayLatencyCount),
                Average(gpuLatency, gpuLatencyCount),
                Average(animationError, animationErrorCount),
                Average(pcLatency, pcLatencyCount),
                windowFrames > 0 ? dropped * 100.0 / windowFrames : 0,
                chain.Count,
                latest.PresentMode,
                latest.FrameType,
                latest.SyncInterval,
                latest.PresentFlags,
                latest.Runtime,
                latest.AllowsTearing,
                chain.LastPresentQpc);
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
