using System;

namespace SyncVerse {
    /// <summary>How a room's <c>Unreliable</c> view state travels right now (CONTRACT §2.13, pilot).</summary>
    public enum SyncVerseTransport {
        /// <summary>The room WebSocket (always used for everything else, and the fallback for state).</summary>
        WebSocket = 0,
        /// <summary>HTTP/3 WebTransport datagrams.</summary>
        WebTransport = 1,
        /// <summary>WebRTC data channel (unordered, no retransmits).</summary>
        WebRtc = 2,
    }

    /// <summary>Side-channel counters, cumulative across rebinds.</summary>
    public struct DatagramStats {
        /// <summary><c>Unreliable</c> and <c>UnreliableRPC</c> frames received over the side channel and handled.</summary>
        public int Received;
        /// <summary>Frames that arrived on the side channel but were neither <c>Unreliable</c> nor <c>UnreliableRPC</c> (dropped).</summary>
        public int Rejected;
        /// <summary>Sends lost to a full queue (congestion). Stale state is worthless, so it is not moved to the WebSocket.</summary>
        public int Dropped;

        public override string ToString () {
            return $"rx {Received} rej {Rejected} drop {Dropped}";
        }
    }

    /// <summary>What <see cref="DatagramBindResponse"/>(Ok) handed out, plus the room socket URL (signalling goes next to it).</summary>
    internal sealed class DatagramBind {
        public string Url;
        public string Token;
        public string CertHash;
        public int MaxDatagramSize;
        public DatagramTransport Transports;
        public string RoomUrl;
    }

    /// <summary>
    /// One side channel. Starts connecting when the connector returns it; then exactly one of <see cref="OnOpen"/> or
    /// <see cref="OnFail"/> fires, and after an open, <see cref="OnFrame"/>s and at most one <see cref="OnClose"/>.
    /// <see cref="Close"/> silences it. Callbacks run on the main thread (from the runner's pump).
    /// </summary>
    internal interface IDatagramChannel {
        SyncVerseTransport Kind { get; }
        /// <summary>Sends one frame. False only when the channel is closed; a full queue drops (counted in <see cref="Dropped"/>).</summary>
        bool Send (ArraySegment<byte> frame);
        int Dropped { get; }
        void Close ();
        Action OnOpen { get; set; }
        Action<string> OnFail { get; set; }
        /// <summary>The segment is only valid during the call.</summary>
        Action<ArraySegment<byte>> OnFrame { get; set; }
        Action OnClose { get; set; }
    }

    internal interface IDatagramConnector {
        /// <summary>Side channels this runtime can open (WebGL: what the browser has; native: WebRTC with com.unity.webrtc and <see cref="SyncVerseSettings.NativeWebRtc"/>).</summary>
        DatagramTransport Supported { get; }
        /// <summary>Starts opening <paramref name="kind"/>; gives up after <paramref name="timeoutMs"/> (OnFail "timeout").</summary>
        IDatagramChannel Open (SyncVerseTransport kind, DatagramBind bind, int timeoutMs);
        /// <summary>Delivers queued channel events (open, fail, frames, close) on the main thread. Cheap when idle.</summary>
        void Pump ();
    }

    /// <summary>Picks the platform connector: the WebGL jslib in WebGL players; elsewhere native WebRTC when asked for and installed.</summary>
    internal static class DatagramConnectors {
        /// <summary>True when this build has the native WebRTC connector (<c>com.unity.webrtc</c> 3.0+ installed, not WebGL).</summary>
        public static bool HasNativeWebRtc {
            get {
#if SYNCVERSE_WEBRTC && !UNITY_WEBGL
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// WebGL players: the browser (WebRTC, then WebTransport). Elsewhere: the native WebRTC data channel when
        /// <paramref name="nativeWebRtc"/> is on and <c>com.unity.webrtc</c> is installed; otherwise none (WebSocket only).
        /// </summary>
        public static IDatagramConnector For (bool nativeWebRtc) {
#if UNITY_WEBGL && !UNITY_EDITOR
            return WebGLDatagramConnector.Instance;
#elif SYNCVERSE_WEBRTC && !UNITY_WEBGL
            return nativeWebRtc ? (IDatagramConnector) NativeWebRtcDatagramConnector.Instance : NullDatagramConnector.Instance;
#else
            if (nativeWebRtc && !warnedNoWebRtc) {
                warnedNoWebRtc = true;
                SyncVerseLog.Warning ("NativeWebRtc is on, but com.unity.webrtc 3.0+ is not installed (or this is WebGL in the editor): state stays on the WebSocket.");
            }
            return NullDatagramConnector.Instance;
#endif
        }

#if !(SYNCVERSE_WEBRTC && !UNITY_WEBGL)
        static bool warnedNoWebRtc;
#endif

        public static IDatagramConnector Default => For (SyncVerseRoom.NativeWebRtcByDefault);

        /// <summary><c>ws(s)://host:port/...</c> → <c>http(s)://host:port/rtc</c> (the JS SDK's <c>rtcSignalUrl</c>).</summary>
        public static string RtcSignalUrl (string roomUrl) {
            if (roomUrl.StartsWith ("ws", StringComparison.OrdinalIgnoreCase)) roomUrl = "http" + roomUrl.Substring (2);
            var u = new Uri (roomUrl);
            return u.Scheme + "://" + u.Authority + "/rtc";
        }
    }

    /// <summary>No datagram side channel on this platform (or native WebRTC is off): rooms stay on the WebSocket.</summary>
    internal sealed class NullDatagramConnector : IDatagramConnector {
        public static readonly NullDatagramConnector Instance = new NullDatagramConnector ();
        public DatagramTransport Supported => DatagramTransport.None;

        public IDatagramChannel Open (SyncVerseTransport kind, DatagramBind bind, int timeoutMs) {
            throw new NotSupportedException ("No datagram side channel on this platform");
        }

        public void Pump () { }
    }
}
