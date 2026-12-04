namespace InfoPanel.FPS.Etw
{
    public readonly record struct FrameTimeSnapshot(
        double Fps,
        double FrameTimeMs,
        double OnePercentLowFps,
        double ZeroPointOnePercentLowFps,
        int FrameTimeCount,
        long LastPresentTimestamp,
        string Runtime,
        int SyncInterval,
        double[]? RecentFrameTimes);

    /// <summary>
    /// Tracks Present events per swap chain. A process can have more than one swap chain
    /// (browser WebViews, overlays), so mixing them inflates FPS and produces sub-millisecond
    /// outliers. We keep a ring buffer per swap chain and report the busiest one, or the one
    /// matching the monitored window when known.
    /// </summary>
    public sealed class FrameTimeCalculator
    {
        public const int MaxFrameSamples = 1000;
        private const long MinFrameTimeTicks = TimeSpan.TicksPerMillisecond / 10; // 0.1 ms
        private const long MaxFrameTimeTicks = TimeSpan.TicksPerSecond * 10;      // 10 s
        private const long RecentWindowTicks = TimeSpan.TicksPerSecond;

        private sealed class SwapChainState
        {
            public required string Key { get; init; }
            public required string Runtime { get; init; }
            public long LastTimestamp;
            public long LastPresentTimestamp;
            public int SyncInterval;
            public int SeenFrames;
            public readonly long[] FrameTimes = new long[MaxFrameSamples];
            public readonly long[] Sorted = new long[MaxFrameSamples];
            public int Index;
            public int Count;
            public readonly Queue<long> RecentPresents = new();
        }

        private readonly Dictionary<string, SwapChainState> _chains = new(StringComparer.Ordinal);
        private string? _preferredKey;

        public void Reset()
        {
            _chains.Clear();
            _preferredKey = null;
        }

        public void OnPresent(
            long timestampTicks,
            string swapChainKey,
            string runtime,
            bool matchesTargetWindow,
            int syncInterval)
        {
            var state = GetOrCreate(swapChainKey, runtime);
            state.LastPresentTimestamp = timestampTicks;
            state.SyncInterval = syncInterval;

            TrimRecent(state, timestampTicks);
            state.RecentPresents.Enqueue(timestampTicks);

            if (matchesTargetWindow)
                _preferredKey = swapChainKey;

            if (state.LastTimestamp != 0)
            {
                long delta = timestampTicks - state.LastTimestamp;

                // Skip the first few deltas after (re)starting: the provider may have just been
                // enabled and the first events can be buffered/catch-up, producing a huge frame time.
                if (state.SeenFrames >= 2
                    && delta >= MinFrameTimeTicks
                    && delta <= MaxFrameTimeTicks)
                {
                    state.FrameTimes[state.Index] = delta;
                    state.Index = (state.Index + 1) % MaxFrameSamples;
                    if (state.Count < MaxFrameSamples)
                        state.Count++;
                }

                state.SeenFrames++;
            }

            state.LastTimestamp = timestampTicks;
        }

        public FrameTimeSnapshot GetSnapshot()
        {
            var state = SelectPrimary();
            if (state == null || state.Count < 2)
                return default;

            long totalTicks = 0;
            int frames = 0;

            // Current FPS over the most recent second of frame times.
            for (int i = 1; i <= state.Count; i++)
            {
                int index = (state.Index - i + MaxFrameSamples) % MaxFrameSamples;
                totalTicks += state.FrameTimes[index];
                frames++;
                if (totalTicks >= RecentWindowTicks)
                    break;
            }

            if (totalTicks <= 0 || frames < 2)
                return default;

            double seconds = totalTicks / (double)TimeSpan.TicksPerSecond;
            double fps = frames / seconds;
            double frameTimeMs = totalTicks / (double)frames / TimeSpan.TicksPerMillisecond;

            double onePercentLow = CalculateLowFps(state, 0.99);
            double zeroPointOnePercentLow = CalculateLowFps(state, 0.999);

            return new FrameTimeSnapshot(
                fps,
                frameTimeMs,
                onePercentLow,
                zeroPointOnePercentLow,
                state.Count,
                state.LastPresentTimestamp,
                state.Runtime,
                state.SyncInterval,
                RecentFrameTimes(state, MaxFrameSamples));
        }

        /// <summary>
        /// The last <paramref name="max"/> frame times of a chain in milliseconds, oldest first.
        /// </summary>
        private static double[] RecentFrameTimes(SwapChainState state, int max)
        {
            int count = Math.Min(state.Count, max);
            if (count <= 0)
                return Array.Empty<double>();

            var times = new double[count];
            int start = (state.Index - count + MaxFrameSamples) % MaxFrameSamples;
            for (int i = 0; i < count; i++)
                times[i] = state.FrameTimes[(start + i) % MaxFrameSamples]
                    / (double)TimeSpan.TicksPerMillisecond;
            return times;
        }

        public bool IsPrimaryKey(string key)
        {
            var primary = SelectPrimary();
            return primary != null && primary.Key == key;
        }

        private SwapChainState? SelectPrimary()
        {
            if (_chains.Count == 0)
                return null;

            long now = DateTime.Now.Ticks;
            foreach (var state in _chains.Values)
                TrimRecent(state, now);

            if (_preferredKey != null
                && _chains.TryGetValue(_preferredKey, out var preferred)
                && preferred.RecentPresents.Count > 0)
            {
                return preferred;
            }

            SwapChainState? best = null;
            foreach (var state in _chains.Values)
            {
                if (best == null
                    || state.RecentPresents.Count > best.RecentPresents.Count
                    || (state.RecentPresents.Count == best.RecentPresents.Count
                        && state.LastPresentTimestamp > best.LastPresentTimestamp))
                {
                    best = state;
                }
            }

            return best;
        }

        private static double CalculateLowFps(SwapChainState state, double percentile)
        {
            if (state.Count < 10)
                return 0;

            Array.Copy(state.FrameTimes, state.Sorted, state.Count);
            Array.Sort(state.Sorted, 0, state.Count);

            int index = (int)(state.Count * percentile);
            index = Math.Clamp(index, 0, state.Count - 1);

            long worstTicks = state.Sorted[index];
            return worstTicks > 0
                ? 1000.0 / (worstTicks / (double)TimeSpan.TicksPerMillisecond)
                : 0;
        }

        private SwapChainState GetOrCreate(string key, string runtime)
        {
            if (!_chains.TryGetValue(key, out var state))
            {
                state = new SwapChainState { Key = key, Runtime = runtime };
                _chains[key] = state;
            }

            return state;
        }

        private static void TrimRecent(SwapChainState state, long nowTicks)
        {
            while (state.RecentPresents.Count > 0
                   && nowTicks - state.RecentPresents.Peek() > RecentWindowTicks)
            {
                state.RecentPresents.Dequeue();
            }
        }
    }
}
