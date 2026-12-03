using System.Runtime.InteropServices;

namespace InfoPanel.FPS.Etw
{
    /// <summary>
    /// Stops named ETW sessions left behind by a previous plugin process.
    /// </summary>
    internal static class TraceSessionControl
    {
        private const uint EventTraceControlStop = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct WNODE_HEADER
        {
            public uint BufferSize;
            public uint ProviderId;
            public ulong HistoricalContext;
            public ulong TimeStamp;
            public Guid Guid;
            public uint ClientContext;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct EVENT_TRACE_PROPERTIES
        {
            public WNODE_HEADER Wnode;
            public uint BufferSize;
            public uint MinimumBuffers;
            public uint MaximumBuffers;
            public uint MaximumFileSize;
            public uint LogFileMode;
            public uint FlushTimer;
            public uint EnableFlags;
            public int AgeLimit;
            public int NumberOfBuffers;
            public uint FreeBuffers;
            public uint EventsLost;
            public uint BuffersWritten;
            public uint LogBuffersLost;
            public uint RealTimeBuffersLost;
            public nint LoggerThreadId;
            public uint LogFileNameOffset;
            public uint LoggerNameOffset;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint ControlTrace(
            ulong sessionHandle,
            string sessionName,
            ref EVENT_TRACE_PROPERTIES properties,
            uint controlCode);

        public static void Stop(string sessionName)
        {
            var properties = new EVENT_TRACE_PROPERTIES
            {
                Wnode = new WNODE_HEADER
                {
                    BufferSize = (uint)Marshal.SizeOf<EVENT_TRACE_PROPERTIES>(),
                    Guid = Guid.Empty,
                    Flags = 0x20000,
                },
                LoggerNameOffset = (uint)Marshal.SizeOf<EVENT_TRACE_PROPERTIES>(),
                LogFileNameOffset = 0,
            };

            _ = ControlTrace(0, sessionName, ref properties, EventTraceControlStop);
        }
    }
}
