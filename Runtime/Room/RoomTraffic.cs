namespace SyncVerse {
    /// <summary>
    /// Read-only traffic counters of one room connection, for the editor diagnostics panel. Cumulative since the
    /// connection opened; a new <see cref="SyncVerseRoom"/> starts at zero. Not part of the public API: the counters only
    /// observe frames the room already sends and receives and never change what goes on the wire.
    /// </summary>
    internal sealed class RoomTraffic {
        /// <summary>Frames received (WebSocket and datagram side channel).</summary>
        public long FramesIn { get; private set; }
        /// <summary>Frames sent (WebSocket and datagram side channel).</summary>
        public long FramesOut { get; private set; }
        public long BytesIn { get; private set; }
        public long BytesOut { get; private set; }

        /// <summary>
        /// Buffered log entries (instantiates and buffered RPCs) the server replayed to us before our join completed. The
        /// server sends its whole log on open, so this is the room's log size as seen when we joined.
        /// </summary>
        public int ReplayedOnJoin { get; private set; }

        internal void CountIn (int bytes) {
            FramesIn++;
            BytesIn += bytes;
        }

        internal void CountOut (int bytes) {
            FramesOut++;
            BytesOut += bytes;
        }

        internal void CountReplayed () {
            ReplayedOnJoin++;
        }
    }
}
