using System;

namespace SyncVerse {
    /// <summary>
    /// The datagram side channel of one room connection (CONTRACT §2.13, pilot); a port of syncverse-js
    /// <c>SyncVerseRoom.bindDatagrams</c>. After joining it binds (DatagramBindRequest → Response), opens the best side
    /// channel the server advertises and this runtime has (WebRTC, then WebTransport), and carries <c>Unreliable</c>
    /// frames that fit <c>maxDatagramSize</c>. Everything else, and every failure, stays on the WebSocket.
    /// <list type="bullet">
    /// <item>The bind round trip (<see cref="BindTimeoutSeconds"/>, 1.5 s) and the channel setup (<see cref="ConnectTimeoutMs"/>, 4 s) have separate budgets.</item>
    /// <item>The bind token is single use: when WebRTC fails after signalling, WebTransport gets a fresh bind.</item>
    /// <item>A channel that closes is rebound after 1 s, 2 s, 4 s ... 30 s, at most 8 tries in a row (reset after 10 s of uptime).</item>
    /// <item>A first bind that fails (no answer, timeout, every channel failing) is tried once more after
    /// <see cref="FirstRetrySeconds"/> (2 s), with a fresh bind. A server that answers Unavailable or refuses the bind,
    /// and a runtime or server with no transport in common, are final: the room stays on the WebSocket.</item>
    /// </list>
    /// </summary>
    internal sealed class DatagramLink {
        readonly IDatagramConnector connector;
        readonly Action<uint> sendBindRequest;
        readonly Func<double> clock;
        readonly string roomUrl;

        public float BindTimeoutSeconds = 1.5f;
        public int ConnectTimeoutMs = 4000;
        /// <summary>Delay before the one retry of a failed first bind.</summary>
        public float FirstRetrySeconds = 2f;

        public SyncVerseTransport Transport => channel != null ? channel.Kind : SyncVerseTransport.WebSocket;
        /// <summary>Why <see cref="Transport"/> is what it is: "bound", "off", "unavailable", "no answer", "timeout", "channel closed", ...</summary>
        public string Reason { get; private set; } = "off";
        public bool IsRunning => running;
        /// <summary>A DatagramBindRequest is waiting for its answer.</summary>
        public bool IsBindPending => pendingRequestId != 0;
        /// <summary>Largest frame that goes as one datagram (0 when unbound).</summary>
        public int MaxDatagramSize => channel != null ? maxSize : 0;

        public DatagramStats Stats {
            get {
                var s = counts;
                if (channel != null) s.Dropped += channel.Dropped;
                return s;
            }
        }

        /// <summary>(transport, reason) whenever state moves to a side channel ("bound") or a bind/channel fails.</summary>
        public event Action<SyncVerseTransport, string> OnTransportChanged;
        /// <summary>A validated <c>Unreliable</c> / <c>UnreliableRPC</c> frame from the side channel. Only valid during the call.</summary>
        public event Action<ArraySegment<byte>> OnFrame;

        bool running;
        uint nextRequestId;
        uint pendingRequestId;
        double pendingDeadline;
        IDatagramChannel channel;
        IDatagramChannel connecting;
        double connectDeadline;
        int maxSize;
        DatagramTransport tried;
        DatagramBindResponse lastResponse;
        bool rebindCycle;
        bool firstRetryUsed;
        bool retryIsFirst;
        string lastFailure;
        double retryAt = -1;
        int attempt;
        double boundAt;
        DatagramStats counts;

        public DatagramLink (IDatagramConnector connector, string roomUrl, Action<uint> sendBindRequest, Func<double> clock) {
            this.connector = connector ?? NullDatagramConnector.Instance;
            this.roomUrl = roomUrl ?? string.Empty;
            this.sendBindRequest = sendBindRequest ?? throw new ArgumentNullException (nameof (sendBindRequest));
            this.clock = clock ?? throw new ArgumentNullException (nameof (clock));
        }

        /// <summary>Call once joined.</summary>
        public void Start () {
            if (running) return;
            running = true;
            attempt = 0;
            firstRetryUsed = false;
            retryIsFirst = false;
            BeginCycle (false);
        }

        /// <summary>Call on disconnect: closes the channel, forgets pending binds and the rebind timer.</summary>
        public void Stop () {
            running = false;
            pendingRequestId = 0;
            retryAt = -1;
            attempt = 0;
            retryIsFirst = false;
            CancelConnecting ();
            Retire ();
            Reason = "off";
        }

        /// <summary>
        /// Sends an <c>Unreliable</c> or <c>UnreliableRPC</c> frame over the side channel when it is up and the frame fits. False: send it over
        /// the WebSocket (each frame takes exactly one path).
        /// </summary>
        /// <summary>Low byte of the u16 type of the frames allowed on the side channel (high byte must be 0).</summary>
        internal static bool IsDatagramType (byte type) {
            return type == (byte) RoomMessageType.Unreliable || type == (byte) RoomMessageType.UnreliableRPC;
        }

        public bool TrySend (ArraySegment<byte> frame) {
            if (channel == null || frame.Count > maxSize) return false;
            return channel.Send (frame);
        }

        public void Tick () {
            if (!running) return;
            double now = clock ();
            if (pendingRequestId != 0 && now >= pendingDeadline) {
                pendingRequestId = 0;
                Fail ("no answer");
            }
            if (connecting != null && now >= connectDeadline) {
                // The connector enforces its own budget; this is the backstop if it never answers.
                var c = connecting;
                CancelConnecting ();
                ConnectFailed (c, "timeout", true);
            }
            if (retryAt >= 0 && now >= retryAt) {
                retryAt = -1;
                // The first-bind retry is a first cycle again: if it fails too, the room stays on the WebSocket.
                bool rebind = !retryIsFirst;
                retryIsFirst = false;
                if (channel == null && connecting == null && pendingRequestId == 0) BeginCycle (rebind);
            }
        }

        /// <summary>Returns true when the response belonged to this link.</summary>
        public bool HandleBindResponse (DatagramBindResponse res) {
            if (!running || pendingRequestId == 0 || res.RequestId != pendingRequestId) return false;
            pendingRequestId = 0;
            if (res.Status != DatagramBindStatus.Ok || res.Transports == DatagramTransport.None) {
                Fail ("unavailable", false);
                return true;
            }
            lastResponse = res;
            var kind = Pick (res);
            if (kind == SyncVerseTransport.WebSocket) {
                if (lastFailure != null) Fail (lastFailure);
                else Fail ("no common transport", false);
                return true;
            }
            tried |= Bit (kind);
            maxSize = res.MaxDatagramSize;
            var bind = new DatagramBind {
                Url = res.Url, Token = res.Token, CertHash = res.CertHash, MaxDatagramSize = res.MaxDatagramSize,
                Transports = res.Transports, RoomUrl = roomUrl,
            };
            IDatagramChannel ch;
            try {
                ch = connector.Open (kind, bind, ConnectTimeoutMs);
            } catch (Exception ex) {
                ConnectFailed (null, ex.Message, false);
                return true;
            }
            connecting = ch;
            connectDeadline = clock () + ConnectTimeoutMs / 1000.0 + 1.0;
            ch.OnOpen = () => Opened (ch);
            ch.OnFail = (why) => {
                if (ch != connecting) return;
                connecting = null;
                ConnectFailed (ch, why, false);
            };
            return true;
        }

        /// <summary>An older server answered the bind with InvalidMessage ("Unknown message type 13"), or NotJoined.</summary>
        public void HandleBindRefused (string why) {
            if (!running || pendingRequestId == 0) return;
            pendingRequestId = 0;
            Fail (why, false);
        }

        // ---- internals ---------------------------------------------------------

        void BeginCycle (bool rebind) {
            tried = DatagramTransport.None;
            lastResponse = null;
            lastFailure = null;
            rebindCycle = rebind;
            RequestBind ();
        }

        void RequestBind () {
            if (connector.Supported == DatagramTransport.None) {
                Fail ("unavailable on this platform", false);
                return;
            }
            uint id = ++nextRequestId;
            if (id == 0) id = ++nextRequestId;
            pendingRequestId = id;
            pendingDeadline = clock () + BindTimeoutSeconds;
            sendBindRequest (id);
        }

        /// <summary>WebRTC first, then WebTransport: advertised by the server, available here, not tried this cycle.</summary>
        SyncVerseTransport Pick (DatagramBindResponse res) {
            var usable = res.Transports & connector.Supported & ~tried;
            if ((usable & DatagramTransport.WebRtc) != 0) return SyncVerseTransport.WebRtc;
            if ((usable & DatagramTransport.WebTransport) != 0 && !string.IsNullOrEmpty (res.Url)) return SyncVerseTransport.WebTransport;
            return SyncVerseTransport.WebSocket;
        }

        static DatagramTransport Bit (SyncVerseTransport kind) {
            return kind == SyncVerseTransport.WebRtc ? DatagramTransport.WebRtc
                : kind == SyncVerseTransport.WebTransport ? DatagramTransport.WebTransport : DatagramTransport.None;
        }

        void ConnectFailed (IDatagramChannel ch, string why, bool timedOut) {
            if (!running) return;
            lastFailure = string.IsNullOrEmpty (why) ? (timedOut ? "timeout" : "failed") : why;
            // Another transport may be left (WebTransport after WebRTC). The failed attempt may have spent the token, so bind again.
            if (lastResponse != null && Pick (lastResponse) != SyncVerseTransport.WebSocket) {
                RequestBind ();
                return;
            }
            Fail (lastFailure);
        }

        void Opened (IDatagramChannel ch) {
            if (ch != connecting) return;
            connecting = null;
            if (!running) {
                ch.Close ();
                return;
            }
            channel = ch;
            boundAt = clock ();
            ch.OnFrame = (frame) => {
                if (channel != ch) return;
                // The side channel carries Unreliable state and fast RPCs only; anything else (a forged or confused peer) is dropped.
                if (frame.Count < 8 || !IsDatagramType (frame.Array[frame.Offset]) || frame.Array[frame.Offset + 1] != 0) {
                    counts.Rejected++;
                    return;
                }
                counts.Received++;
                OnFrame?.Invoke (frame);
            };
            ch.OnClose = () => {
                if (channel != ch) return;
                Retire ();
                // A channel that lived a while starts the backoff over; one that keeps dying backs off further.
                if (clock () - boundAt > 10.0) attempt = 0;
                Reason = "channel closed";
                OnTransportChanged?.Invoke (SyncVerseTransport.WebSocket, Reason);
                ScheduleRebind ();
            };
            Reason = "bound";
            SyncVerseLog.Info ($"Room: Unreliable state now over {ch.Kind} (max {maxSize} bytes)");
            OnTransportChanged?.Invoke (ch.Kind, Reason);
        }

        /// <param name="retryable">False for answers that will not change (Unavailable, refused, nothing in common).</param>
        void Fail (string why, bool retryable = true) {
            if (!running) return;
            Reason = why;
            SyncVerseLog.Info ($"Room: Unreliable state stays on the WebSocket ({why})");
            OnTransportChanged?.Invoke (SyncVerseTransport.WebSocket, why);
            if (rebindCycle) ScheduleRebind ();
            else if (retryable && !firstRetryUsed && retryAt < 0) {
                firstRetryUsed = true;
                retryIsFirst = true;
                retryAt = clock () + FirstRetrySeconds;
            }
        }

        void ScheduleRebind () {
            if (!running || retryAt >= 0 || attempt >= 8) return;
            double delay = Math.Min (30.0, Math.Pow (2, attempt++));
            retryAt = clock () + delay;
        }

        void CancelConnecting () {
            var c = connecting;
            connecting = null;
            if (c == null) return;
            c.OnOpen = null;
            c.OnFail = null;
            c.Close ();
        }

        /// <summary>Forgets the current channel (closing it) and banks its drop count.</summary>
        void Retire () {
            var ch = channel;
            channel = null;
            if (ch == null) return;
            counts.Dropped += ch.Dropped;
            ch.OnFrame = null;
            ch.OnClose = null;
            ch.Close ();
        }
    }
}
