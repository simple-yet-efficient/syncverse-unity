using System;
using System.Collections.Generic;
using JamesFrowen.SimpleWeb;
using UnityEngine;

namespace SyncVerse {
    public enum RoomState {
        Disconnected,
        Connecting,
        /// <summary>Socket open; receiving room state but not a player yet.</summary>
        Connected,
        Joining,
        Joined,
    }

    /// <summary>One server-held token as this client last heard it (CONTRACT §2.15).</summary>
    public sealed class TokenState {
        public ushort TokenId { get; internal set; }
        /// <summary>Player id, <see cref="TokenEvent.HolderMaster"/> (the master client, e.g. a bot it runs), or 0 (nobody).</summary>
        public ushort HolderId { get; internal set; }
        public string HolderKey { get; internal set; } = string.Empty;
        /// <summary>Server ms (see <see cref="SyncVerseRoom.ServerTimeMs"/>) when it explodes; 0 = disarmed.</summary>
        public uint Deadline { get; internal set; }
        public bool Armed => Deadline != 0;

        public override string ToString () {
            return $"token {TokenId}: holder {HolderId}/{HolderKey}{(Armed ? $" until {Deadline}" : " (disarmed)")}";
        }
    }

    /// <summary>
    /// A live connection to one room. Create it via <see cref="SyncVerseMaster.ConnectToRoom"/>, wait for
    /// <see cref="OnConnected"/>, then <see cref="Join"/>. From then on: players, props, views, RPCs, ownership.
    /// All callbacks run on the main thread.
    /// </summary>
    public sealed class SyncVerseRoom {
        /// <summary>The most recently created room. Views and scene objects use it.</summary>
        public static SyncVerseRoom Current { get; private set; }

        public RoomInfo Info { get; }
        public RoomState State { get; private set; } = RoomState.Disconnected;
        public bool IsConnected => State >= RoomState.Connected;
        public bool IsJoined => State == RoomState.Joined;

        public Player LocalPlayer { get; }
        public Player MasterClient { get; private set; }
        public bool IsMasterClient => IsJoined && MasterClient == LocalPlayer;

        readonly Dictionary<ushort, Player> players = new Dictionary<ushort, Player> ();
        /// <summary>Everyone who has joined, including the local player once joined.</summary>
        public IReadOnlyDictionary<ushort, Player> Players => players;
        public int PlayerCount => players.Count;

        public StringDictionary Props { get; } = new StringDictionary ();
        public StringDictionary PublicProps { get; } = new StringDictionary ();
        public bool IsOpen { get; private set; } = true;
        public bool IsVisible { get; private set; } = true;

        readonly Dictionary<uint, SyncVerseView> views = new Dictionary<uint, SyncVerseView> ();
        /// <summary>All known views: scene views and instantiated ones, by view id.</summary>
        public IReadOnlyDictionary<uint, SyncVerseView> Views => views;

        // ---- ping ------------------------------------------------------------------

        /// <summary>Seconds between round-trip probes. 0 disables.</summary>
        public float PingInterval = 2f;
        /// <summary>Smoothed round-trip time in ms, or -1 until the first pong. Also see <see cref="OnPingUpdated"/>.</summary>
        public int Ping { get; private set; } = -1;
        /// <summary>The most recent raw round-trip time in ms.</summary>
        public int LastRoundTrip { get; private set; } = -1;
        /// <summary>
        /// Append <see cref="LastRoundTrip"/> to each ping (server feature "pingRtt", relay 0.4.0) so the server knows
        /// this player's latency. Set by <see cref="SyncVerseMaster.ConnectToRoom"/> from the Welcome; leave false
        /// for older servers.
        /// </summary>
        public bool SendRttInPings;
        /// <summary>Fires after every pong with the smoothed <see cref="Ping"/>.</summary>
        public event Action<int> OnPingUpdated;

        float nextPingAt;
        bool pingInFlight;

        // ---- datagram side channel (CONTRACT §2.13, pilot) -------------------------

        /// <summary>Default for <see cref="UseDatagrams"/> of new rooms; <see cref="SyncVerseMaster.Connect(SyncVerseSettings)"/> sets it from <see cref="SyncVerseSettings.UseDatagrams"/>.</summary>
        public static bool UseDatagramsByDefault = true;
        /// <summary>
        /// Android, iOS, desktop: open a native WebRTC data channel for state (needs <c>com.unity.webrtc</c> 3.0+ in the
        /// project). Off by default; <see cref="SyncVerseMaster.Connect(SyncVerseSettings)"/> sets it from
        /// <see cref="SyncVerseSettings.NativeWebRtc"/>. Read when a room is created. No effect in WebGL players.
        /// </summary>
        public static bool NativeWebRtcByDefault = false;
        /// <summary>
        /// Send <c>Unreliable</c> view state over a datagram side channel (WebGL: WebRTC, then WebTransport) when the server
        /// offers one. Read when the join succeeds. Everything else, and every fallback, uses the WebSocket.
        /// </summary>
        public bool UseDatagrams = UseDatagramsByDefault;
        /// <summary>Where <c>Unreliable</c> state goes right now. Reliable traffic always uses the WebSocket.</summary>
        public SyncVerseTransport Transport => datagrams != null ? datagrams.Transport : SyncVerseTransport.WebSocket;
        /// <summary>Why <see cref="Transport"/> is what it is ("bound", "off", "unavailable on this platform", "no answer", "timeout", ...).</summary>
        public string TransportReason => datagrams != null ? datagrams.Reason : (UseDatagrams ? "off" : "disabled");
        /// <summary>Side-channel counters (received, rejected, dropped under congestion).</summary>
        public DatagramStats DatagramStats => datagrams != null ? datagrams.Stats : default;
        /// <summary>(transport, reason) when state moves onto a side channel or back to the WebSocket.</summary>
        public event Action<SyncVerseTransport, string> OnTransportChanged;

        DatagramLink datagrams;
        internal IDatagramConnector DatagramConnector = DatagramConnectors.Default;
        uint pingSentAt;

        /// <summary>
        /// Estimate of the server's clock in ms (u32, wraps), built from pongs (server stamp + half the round trip).
        /// Every client in a room shares it, so timestamps stamped with it can be compared across machines.
        /// Valid once <see cref="HasServerTime"/> is true.
        /// </summary>
        public uint ServerTimeMs => unchecked (LocalMs + serverTimeOffset);
        public bool HasServerTime { get; private set; }

        /// <summary>
        /// The latest server stamp (ms) on anything the server sent us (pongs, token events), 0 before the first. The socket
        /// is in order, so whatever the server did before this moment has reached us; a deadline the server ran out before
        /// it has had its event delivered already.
        /// </summary>
        public uint ServerTimeHeard { get; private set; }
        uint serverTimeOffset;

        void Heard (uint serverTime) {
            if (ServerTimeHeard == 0 || (int) unchecked (serverTime - ServerTimeHeard) > 0) ServerTimeHeard = serverTime;
        }
        int bestRttMs;

        /// <summary>Local monotonic clock in ms (u32, wraps).</summary>
        public static uint NowMs => (uint) (Time.realtimeSinceStartupAsDouble * 1000.0);

        // ---- features, resume, tokens, server RTT (server 0.6.0) ----------------------

        /// <summary>
        /// Features of the server: the master Welcome's list until the join succeeds, then the room node's own list from
        /// the join response (servers 0.6.0+). Empty for very old servers.
        /// </summary>
        public IReadOnlyCollection<string> Features => features;
        public bool HasFeature (string name) { return name != null && features.Contains (name); }
        HashSet<string> features = new HashSet<string> ();

        /// <summary>
        /// When the server offers "resume": ask it to hold our seat on a drop, and reconnect on our own within the window
        /// (CONTRACT §2.14). The game sees <see cref="OnConnectionLost"/> / <see cref="OnResumed"/> instead of a leave and
        /// rejoin: same player id, master role, views and tokens. Read when joining.
        /// </summary>
        public bool AutoResume = true;
        /// <summary>When the server offers "rtt": receive the server-measured RTT of every player (<see cref="Player.ServerRtt"/>). Read when joining.</summary>
        public bool ReceiveServerRtt = true;
        /// <summary>True between <see cref="OnConnectionLost"/> and <see cref="OnResumed"/> (or the disconnect). <see cref="State"/> stays Joined.</summary>
        public bool IsResuming { get; private set; }
        /// <summary>The socket dropped and the SDK is resuming. State frames are dropped, other sends are queued (up to 256).</summary>
        public event Action OnConnectionLost;
        /// <summary>Back in the room on a new socket, state reconciled, queued frames sent.</summary>
        public event Action OnResumed;
        /// <summary>(player, connected): another player's socket dropped (seat held) or came back.</summary>
        public event Action<Player, bool> OnPlayerConnectionChanged;
        /// <summary>Server-held tokens by id. Updated before <see cref="OnTokenEvent"/> fires.</summary>
        public IReadOnlyDictionary<ushort, TokenState> Tokens => tokens;
        /// <summary>Every token event, including rejections of your own requests (kind Rejected, to you only).</summary>
        public event Action<TokenEvent> OnTokenEvent;
        /// <summary>A <see cref="PlayerRttEvent"/> updated <see cref="Player.ServerRtt"/>.</summary>
        public event Action OnPlayerRttUpdated;

        public const int MaxQueuedWhileResuming = 256;
        const float ResumeRetrySeconds = 0.5f;
        /// <summary>
        /// How long the resume snapshot may go without a single frame before the SDK closes it itself instead of waiting
        /// for its own Resumed event. The server sends that event right after the snapshot, so it only takes this long if it
        /// never comes: without a bound the room would stay <see cref="IsResuming"/> (sends queued) until it drops. A
        /// snapshot that is still arriving keeps it open, and a fallback close prunes nothing (see ResumeSnapshot).
        /// </summary>
        public const float ResumeFinishFallbackSeconds = 2f;

        readonly Dictionary<ushort, TokenState> tokens = new Dictionary<ushort, TokenState> ();
        string resumeCredential = string.Empty;
        int resumeWindowMs;
        bool leaving, kickedOut;
        float resumeDeadline, nextResumeAttemptAt;
        ushort resumeMasterId;
        readonly ResumeSnapshot snapshot = new ResumeSnapshot ();
        /// <summary>
        /// Other players we last heard were Suspended, and when (local s). A replayed join in our own resume snapshot does
        /// not prove they are back: the relay replays every seated player, away or not (council R2 M5). They count as back
        /// on their own Resumed, on live traffic from them, or once the relay's resume window is over without a leave.
        /// </summary>
        readonly Dictionary<ushort, float> suspendedAt = new Dictionary<ushort, float> ();
        /// <summary>After the relay's resume window, how long a PlayerLeft may still take to reach us (s).</summary>
        internal const float SuspendedLeaveSlackSeconds = 2f;
        /// <summary>Views we instantiated while resuming: their Instantiate is still in our queue, so no snapshot has them.</summary>
        readonly HashSet<uint> spawnedWhileResuming = new HashSet<uint> ();
        readonly List<byte[]> resumeQueue = new List<byte[]> ();

        // ---- voice grants ----------------------------------------------------------

        sealed class PendingVoiceGrant {
            public Action<string> Callback;
            public float Deadline;
        }

        readonly Dictionary<uint, PendingVoiceGrant> voiceGrants = new Dictionary<uint, PendingVoiceGrant> ();
        uint nextVoiceGrantId;

        // ---- events ----------------------------------------------------------------

        public event Action OnConnected;
        public event Action OnDisconnected;
        public event Action OnJoined;
        public event Action<JoinAsPlayerResponseStatus> OnJoinFailed;
        public event Action<Player> OnPlayerJoined;
        public event Action<Player> OnPlayerLeft;
        /// <summary>(player, delta)</summary>
        public event Action<Player, StringDictionary> OnPlayerPropsChanged;
        public event Action<StringDictionary> OnRoomPropsChanged;
        public event Action<StringDictionary> OnRoomPublicPropsChanged;
        public event Action OnRoomOptionsChanged;
        public event Action<Player> OnMasterClientChanged;
        /// <summary>(view, previousOwner, newOwner). Owners may be null if that player is unknown.</summary>
        public event Action<SyncVerseView, Player, Player> OnOwnershipChanged;
        /// <summary>Someone asked for a view you own (mode Request). Call view.TransferOwnership to grant.</summary>
        public event Action<SyncVerseView, Player> OnOwnershipRequested;
        public event Action<SyncVerseView> OnViewInstantiated;
        /// <summary>Fires right before a networked object is destroyed locally.</summary>
        public event Action<SyncVerseView> OnViewDestroyed;
        public event Action<RoomErrorCode, string> OnError;
        /// <summary>
        /// The room server refused this connection before it opened (cloud: <see cref="ConnectErrorCode.InvalidTicket"/>,
        /// <see cref="ConnectErrorCode.QuotaExceeded"/>; self-host: <see cref="ConnectErrorCode.RoomNotFound"/>).
        /// Fires after OnDisconnected, once the SDK has asked the server's /check endpoint for the reason.
        /// An expired ticket (~30 s) is fixed by fetching the room again from the master.
        /// </summary>
        public event Action<ConnectErrorCode, string> OnConnectRejected;
        /// <summary>An operator removed the local player (dashboard). The server closes the socket right after.</summary>
        public event Action<string> OnKicked;
        /// <summary>
        /// The room's master client kicked the local player: (kicker, reason, rejoinBlockedSeconds). The server closes the
        /// socket right after (4009) and refuses a rejoin to this room for rejoinBlockedSeconds (join status Kicked).
        /// The kicker may be null if unknown. Server 0.3.0+.
        /// </summary>
        public event Action<Player, byte, uint> OnKickedByMaster;

        /// <summary>Last in-room error the server reported to us (e.g. Kicked), or null.</summary>
        public RoomErrorCode? LastError { get; private set; }
        public string LastErrorMessage { get; private set; }
        /// <summary>Why the connection was refused before it opened (see <see cref="OnConnectRejected"/>), or null.</summary>
        public ConnectError LastConnectError { get; private set; }

        // ---- internals -------------------------------------------------------------

        IRoomSocket client;
        readonly SocketOpener opener;
        readonly Func<double> clock;
        ushort nextViewIndex;
        string pendingNickName;
        StringDictionary pendingProps;

        internal SyncVerseRoom (RoomInfo info, IEnumerable<string> serverFeatures = null) : this (info, serverFeatures, null, null) { }

        /// <summary>Test seam: <paramref name="clock"/> (seconds) and <paramref name="openSocket"/> replace Unity's clock and the WebSocket.</summary>
        internal SyncVerseRoom (RoomInfo info, IEnumerable<string> serverFeatures, Func<double> clock, SocketOpener openSocket) {
            Info = info ?? throw new ArgumentNullException (nameof (info));
            this.clock = clock;
            opener = openSocket;
            LocalPlayer = new Player (this, 0, string.Empty, true);
            if (serverFeatures != null) features = new HashSet<string> (serverFeatures);
            Current = this;
            Connect ();
        }

        void Connect () {
            State = RoomState.Connecting;
            SyncVerseLog.Info ($"Room: connecting to {Info.Server}{(string.IsNullOrEmpty (Info.Ticket) ? "" : " (with ticket)")}");
            client = OpenSocket (Info.ConnectUrl, HandleConnect, HandleDisconnect);
        }

        /// <summary>Events of a replaced socket are ignored, so a late close of an old socket cannot tear down a newer one.</summary>
        IRoomSocket OpenSocket (string url, Action onConnect, Action onDisconnect) {
            IRoomSocket s = null;
            s = (opener ?? WebSocketLink.Open) (url,
                () => { if (s == client) onConnect (); },
                () => { if (s == client) onDisconnect (); },
                (data) => { if (s == client) HandleData (data); });
            return s;
        }

        /// <summary>Seconds on the local monotonic clock (Unity's unless a test supplies one).</summary>
        float Now => clock != null ? (float) clock () : EngineNow ();
        uint LocalMs => clock != null ? (uint) (clock () * 1000.0) : EngineMs ();

        // Engine reads live in their own methods: a method that names an engine call can't even be compiled outside
        // Unity, so tests with a fake clock must never JIT one.
        [System.Runtime.CompilerServices.MethodImpl (System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static float EngineNow () => Time.realtimeSinceStartup;
        [System.Runtime.CompilerServices.MethodImpl (System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static uint EngineMs () => NowMs;
        [System.Runtime.CompilerServices.MethodImpl (System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void LogException (Exception ex) => Debug.LogException (ex);

        /// <summary>Test seam: one frame of <see cref="SyncVerseRunner.OnTick"/>.</summary>
        internal void TickForTests () => Tick ();

        /// <summary>Asks to become a player. Result arrives as <see cref="OnJoined"/> or <see cref="OnJoinFailed"/>.</summary>
        public void Join (string nickName, StringDictionary props = null) {
            if (State == RoomState.Joined || State == RoomState.Joining) {
                SyncVerseLog.Warning ("Room: already joined");
                return;
            }
            pendingNickName = nickName ?? string.Empty;
            pendingProps = props ?? new StringDictionary ();
            if (State != RoomState.Connected) {
                // Sent as soon as the socket opens.
                return;
            }
            SendJoin ();
        }

        void SendJoin () {
            State = RoomState.Joining;
            leaving = false;
            kickedOut = false;
            var flags = JoinFlags.None;
            if (AutoResume && HasFeature ("resume")) flags |= JoinFlags.Resume;
            if (ReceiveServerRtt && HasFeature ("rtt")) flags |= JoinFlags.Rtt;
            Send (JoinAsPlayerRequest.Encode (pendingNickName, pendingProps, flags));
        }

        /// <summary>Leaves gracefully. The server closes the socket; <see cref="OnDisconnected"/> follows.</summary>
        public void Leave () {
            leaving = true;
            if (State == RoomState.Joined && !IsResuming) Send (LeaveRequest.Encode (LocalPlayer.Id));
            else Disconnect ();
        }

        public void Disconnect () {
            switch (DisconnectStep (client != null, IsResuming)) {
                case DisconnectAction.Nothing:
                    return;
                case DisconnectAction.EndResume:
                    // Between resume attempts there is no socket, but the room is still resuming (sends queued).
                    GiveUpResume ("disconnected by the app");
                    return;
            }
            var c = client;
            client = null;
            c.Release ();
            c.Disconnect ();
            Cleanup ();
        }

        internal enum DisconnectAction { Nothing, EndResume, CloseSocket }

        /// <summary>
        /// What <see cref="Disconnect"/> does: close the socket if there is one; with none (between resume attempts) end
        /// the resume, so <see cref="IsResuming"/> clears and no retry follows.
        /// </summary>
        internal static DisconnectAction DisconnectStep (bool hasSocket, bool isResuming) =>
            hasSocket ? DisconnectAction.CloseSocket : isResuming ? DisconnectAction.EndResume : DisconnectAction.Nothing;

        void HandleConnect () {
            State = RoomState.Connected;
            SyncVerseLog.Info ("Room: connected");
            if (opener == null) { // a test drives Tick itself (TickForTests); the runner is an engine object
                SyncVerseRunner.OnTick -= Tick;
                SyncVerseRunner.OnTick += Tick;
            }
            nextPingAt = 0f;
            pingInFlight = false;
            // Scene views must be known before buffered RPCs replay.
            foreach (var view in SyncVerseView.SceneViews) RegisterSceneView (view);
            OnConnected?.Invoke ();
            // Join() may have been called before the socket opened; if it was called from OnConnected it already sent.
            if (State == RoomState.Connected && pendingNickName != null) SendJoin ();
        }

        void HandleDisconnect () {
            bool neverOpened = State == RoomState.Connecting;
            if (client != null) client.Release ();
            client = null;
            if (State == RoomState.Joined && CanResume ()) {
                BeginResume ();
                return;
            }
            Cleanup ();
            if (neverOpened) ExplainFailure (Info.ConnectUrl);
        }

        // ---- resume (CONTRACT §2.14) -----------------------------------------------

        bool CanResume () {
            return AutoResume && !leaving && !kickedOut && resumeWindowMs > 0 && !string.IsNullOrEmpty (resumeCredential) && HasFeature ("resume");
        }

        void BeginResume () {
            IsResuming = true;
            snapshot.Reset ();
            resumeDeadline = Now + resumeWindowMs / 1000f;
            nextResumeAttemptAt = 0f;
            pingInFlight = false;
            StopDatagrams ();
            SyncVerseLog.Warning ($"Room: connection lost, resuming (window {resumeWindowMs} ms)");
            OnConnectionLost?.Invoke ();
            TryResume ();
        }

        void TickResume () {
            if (client != null) {
                // An attempt is in flight. One that never gets anywhere must not keep us here forever.
                if (!snapshot.Open && Now >= resumeDeadline + 2f) GiveUpResume ("no answer");
                else if (snapshot.FallbackDue (Now)) {
                    string why = snapshot.IdleOverdue (Now)
                        ? $"idle for {ResumeFinishFallbackSeconds:0.#} s"
                        : $"open for {ResumeSnapshot.MaxOpenSeconds:0.#} s with live traffic";
                    SyncVerseLog.Warning ($"Room: resume snapshot {why} and no Resumed event; finishing the resume without pruning");
                    snapshot.CloseByFallback (Now);
                    FinishResume (false);
                }
                return;
            }
            if (Now >= resumeDeadline) {
                GiveUpResume ("window ended");
                return;
            }
            if (Now >= nextResumeAttemptAt) TryResume ();
        }

        void TryResume () {
            if (!IsResuming || client != null) return;
            nextResumeAttemptAt = Now + ResumeRetrySeconds;
            string sep = Info.Server.Contains ("?") ? "&" : "?";
            // No ticket: it has expired by now. The credential goes inside the first frame, never in the URL.
            client = OpenSocket (Info.Server + sep + "resume=1", HandleResumeConnect, HandleResumeDisconnect);
        }

        void HandleResumeConnect () {
            client.Send (ResumeRequest.Encode (LocalPlayer.Id, resumeCredential));
        }

        void HandleResumeDisconnect () {
            if (client != null) client.Release ();
            client = null;
            if (!IsResuming) {
                // A resumed socket that drops later: same rules as the first one.
                if (State == RoomState.Joined && CanResume ()) BeginResume ();
                else Cleanup ();
                return;
            }
            // The attempt failed before the snapshot finished (refused upgrade, network still down): retry in the window.
            snapshot.Reset ();
            if (Now >= resumeDeadline) GiveUpResume ("window ended");
        }

        void GiveUpResume (string why) {
            SyncVerseLog.Warning ($"Room: resume failed ({why})");
            IsResuming = false;
            resumeQueue.Clear ();
            if (client != null) {
                var c = client;
                client = null;
                c.Release ();
                c.Disconnect ();
            }
            Cleanup ();
        }

        void HandleResumeResponse (ResumeResponse res) {
            if (!IsResuming) return;
            if (res.Status != ResumeStatus.Ok) {
                GiveUpResume (res.Status.ToString ());
                return;
            }
            resumeCredential = res.Credential ?? string.Empty;
            resumeWindowMs = res.ResumeWindowMs;
            resumeMasterId = res.MasterClientId;
            snapshot.Begin (Now, ViewsKnownToServer ());
            // The server's window restarts if this socket drops too.
            resumeDeadline = Now + resumeWindowMs / 1000f;
            ReplaceProps (Props, res.Props, OnRoomPropsChanged);
            ReplaceProps (PublicProps, res.PublicProps, OnRoomPublicPropsChanged);
            if (IsOpen != res.IsOpen || IsVisible != res.IsVisible) {
                IsOpen = res.IsOpen;
                IsVisible = res.IsVisible;
                OnRoomOptionsChanged?.Invoke ();
            }
        }

        List<uint> ViewsKnownToServer () {
            var ids = new List<uint> ();
            foreach (var id in views.Keys) if (!spawnedWhileResuming.Contains (id)) ids.Add (id);
            return ids;
        }

        /// <summary>Sets <paramref name="target"/> to <paramref name="full"/> and reports the difference as a delta ("" = deleted).</summary>
        static void ReplaceProps (StringDictionary target, StringDictionary full, Action<StringDictionary> changed) {
            var delta = new StringDictionary ();
            foreach (var pair in full) if (!target.TryGetValue (pair.Key, out var old) || old != pair.Value) delta[pair.Key] = pair.Value;
            foreach (var pair in target) if (!full.ContainsKey (pair.Key)) delta[pair.Key] = string.Empty;
            if (delta.Count == 0) return;
            target.Merge (delta);
            changed?.Invoke (delta);
        }

        /// <summary>
        /// Closes the snapshot and flushes the queue. <paramref name="complete"/> (our own Resumed event closed it): also drop
        /// the players, views and tokens the snapshot no longer has. A fallback close prunes nothing yet, since parts of the
        /// snapshot may still be on their way: <see cref="Reconcile"/> does it later, on our late Resumed or when the
        /// trailing window ends.
        /// </summary>
        void FinishResume (bool complete) {
            if (complete) Prune ();
            // A MasterClientChanged after the ResumeResponse is newer than the response's master; never roll it back.
            if (!snapshot.MasterChangedLive && (MasterClient == null || MasterClient.Id != resumeMasterId)) HandleMasterChanged (resumeMasterId);
            IsResuming = false;
            spawnedWhileResuming.Clear ();
            var queued = new List<byte[]> (resumeQueue);
            resumeQueue.Clear ();
            foreach (var frame in queued) client?.Send (new ArraySegment<byte> (frame));
            SyncVerseLog.Info ($"Room: resumed as {LocalPlayer}, {queued.Count} queued frame(s) sent");
            OnResumed?.Invoke ();
            if (IsJoined && !IsResuming) StartDatagrams ();
        }

        /// <summary>Drops the players, views and tokens a complete snapshot (plus what came live since) no longer has.</summary>
        void Prune () {
            foreach (var id in snapshot.PlayersToPrune (players.Keys, LocalPlayer.Id)) {
                var player = GetPlayer (id);
                if (player != null && player != LocalPlayer) RemovePlayer (player);
            }
            foreach (var id in snapshot.ViewsToPrune ()) {
                if (!views.TryGetValue (id, out var view) || view == null || view.IsSceneView) continue;
                views.Remove (id);
                DestroyLocally (view);
            }
            foreach (var id in snapshot.TokensToPrune (tokens.Keys)) {
                // Removed while we were away; the snapshot has no State for it.
                tokens.Remove (id);
                OnTokenEvent?.Invoke (new TokenEvent (0, TokenEventKind.Removed, TokenRejectReason.None, id, 0, string.Empty, 0, string.Empty, ServerTimeMs, 0));
            }
        }

        /// <summary>
        /// The deferred reconcile after a fallback close: the snapshot is complete by now (our late Resumed proves it, or
        /// the trailing window passed with the socket up), and every frame since went through the same bookkeeping.
        /// </summary>
        void Reconcile (string why) {
            SyncVerseLog.Warning ($"Room: reconciling the resume snapshot ({why})");
            Prune ();
        }

        /// <summary>
        /// The handshake failed. Servers refuse before the upgrade with an HTTP error the transport cannot show us,
        /// so ask the server's /check endpoint (same URL incl. ticket) for the reason. Only failed connects pay this.
        /// </summary>
        void ExplainFailure (string url) {
            ConnectDiagnostics.Check (url, (result) => {
                if (!result.IsRefusal) {
                    SyncVerseLog.Warning ($"Room: connection to {Info.Server} failed ({(result.Ok ? "server accepts it now; transient failure" : result.Message)})");
                    return;
                }
                LastConnectError = new ConnectError (result.Code, result.Message);
                SyncVerseLog.Error ($"Room: connection refused: {LastConnectError}");
                OnConnectRejected?.Invoke (result.Code, result.Message);
            });
        }

        void Cleanup () {
            bool wasConnected = State != RoomState.Disconnected;
            State = RoomState.Disconnected;
            IsResuming = false;
            snapshot.Reset ();
            resumeQueue.Clear ();
            resumeCredential = string.Empty;
            resumeWindowMs = 0;
            tokens.Clear ();
            suspendedAt.Clear ();
            spawnedWhileResuming.Clear ();
            if (opener == null) SyncVerseRunner.OnTick -= Tick;
            StopDatagrams ();
            Ping = -1;
            HasServerTime = false;
            ServerTimeHeard = 0;
            LastRoundTrip = -1;
            pingInFlight = false;
            FailVoiceGrants ();
            // Remote objects die with the connection; ours stay so the game can decide.
            foreach (var view in new List<SyncVerseView> (views.Values)) {
                if (view == null) continue;
                view.Detach ();
                if (!view.IsSceneView && !view.WasMine) DestroyLocally (view);
            }
            views.Clear ();
            players.Clear ();
            MasterClient = null;
            LocalPlayer.Id = 0;
            pendingNickName = null;
            if (Current == this) Current = null;
            if (wasConnected) {
                SyncVerseLog.Info ("Room: disconnected");
                OnDisconnected?.Invoke ();
            }
        }

        void Send (ArraySegment<byte> frame) {
            if (IsResuming) {
                QueueWhileResuming (frame);
                return;
            }
            if (client == null) {
                SyncVerseLog.Warning ("Room: not connected, frame dropped");
                return;
            }
            client.Send (frame);
        }

        void QueueWhileResuming (ArraySegment<byte> frame) {
            if (frame.Count < RoomMessage.HeaderSize) return;
            var type = (RoomMessageType) (frame.Array[frame.Offset] | frame.Array[frame.Offset + 1] << 8);
            // State is superseded by the next send anyway; pings would only measure the outage.
            if (type == RoomMessageType.Unreliable || type == RoomMessageType.Reliable || type == RoomMessageType.PingRequest) return;
            if (resumeQueue.Count >= MaxQueuedWhileResuming) {
                SyncVerseLog.Warning ("Room: resume queue full, frame dropped");
                return;
            }
            var copy = new byte[frame.Count];
            Buffer.BlockCopy (frame.Array, frame.Offset, copy, 0, frame.Count);
            resumeQueue.Add (copy);
        }

        void Tick () {
            if (snapshot.EndTrailingIfDue (Now)) Reconcile ($"no Resumed event {ResumeSnapshot.TrailingSeconds:0.#} s after the fallback");
            if (IsResuming) {
                TickResume ();
                return;
            }
            if (suspendedAt.Count > 0) ConfirmOverdueSuspensions ();
            if (voiceGrants.Count > 0) ExpireVoiceGrants ();
            if (datagrams != null) {
                DatagramConnector.Pump ();
                datagrams?.Tick ();
            }
            if (client == null || State < RoomState.Connected || PingInterval <= 0f) return;
            if (Now < nextPingAt) return;
            // A lost pong should not stall the probe forever; re-arm after two intervals.
            if (pingInFlight && Now < nextPingAt + PingInterval) return;
            pingSentAt = LocalMs;
            pingInFlight = true;
            nextPingAt = Now + PingInterval;
            Send (PingRequest.Encode (LocalPlayer.Id, pingSentAt, SendRttInPings ? LastRoundTrip : -1));
        }

        /// <summary>
        /// A player still seated after the relay's resume window (plus slack for the PlayerLeft) is back: the relay drops
        /// anyone who has not resumed by then. Their Resumed went out while we were away ourselves.
        /// </summary>
        void ConfirmOverdueSuspensions () {
            List<ushort> due = null;
            foreach (var pair in suspendedAt) {
                if (!SuspensionOver (pair.Value, Now, resumeWindowMs)) continue;
                if (due == null) due = new List<ushort> ();
                due.Add (pair.Key);
            }
            if (due == null) return;
            foreach (var id in due) {
                var player = GetPlayer (id);
                if (player == null) suspendedAt.Remove (id);
                else ConfirmBack (player, "still seated after the resume window");
            }
        }

        internal static bool SuspensionOver (float suspendedAt, float now, int resumeWindowMs) =>
            now - suspendedAt >= resumeWindowMs / 1000f + SuspendedLeaveSlackSeconds;

        /// <summary>Live traffic sent by a player we took for away (not a snapshot replay) proves they are back.</summary>
        void HeardFrom (ushort playerId) {
            if (playerId == 0 || suspendedAt.Count == 0 || IsResuming || snapshot.Open) return;
            if (!suspendedAt.ContainsKey (playerId)) return;
            var player = GetPlayer (playerId);
            if (player != null && player != LocalPlayer) ConfirmBack (player, "live traffic");
        }

        void ConfirmBack (Player player, string why) {
            suspendedAt.Remove (player.Id);
            if (player.IsConnected) return;
            SyncVerseLog.Info ($"Room: {player} is back ({why})");
            player.IsConnected = true;
            OnPlayerConnectionChanged?.Invoke (player, true);
        }

        void HandlePong (PongResponse pong) {
            Heard (pong.ServerTime);
            if (!pingInFlight || pong.ClientTime != pingSentAt) return;
            pingInFlight = false;
            int rtt = (int) unchecked (LocalMs - pong.ClientTime);
            if (rtt < 0 || rtt > 60_000) return;
            LastRoundTrip = rtt;
            Ping = Ping < 0 ? rtt : Mathf.RoundToInt (Ping * 0.7f + rtt * 0.3f);

            // Server "now" ≈ its stamp plus half the trip back. The sample with the smallest round trip has the
            // smallest asymmetry error, so prefer it (NTP style); let the bar creep up so a worse network still updates.
            uint estimate = unchecked (pong.ServerTime + (uint) (rtt / 2));
            uint offset = unchecked (estimate - LocalMs);
            if (!HasServerTime || rtt <= bestRttMs + 2) {
                serverTimeOffset = offset;
                bestRttMs = rtt;
                HasServerTime = true;
            } else {
                bestRttMs = Mathf.Min (rtt, bestRttMs + 1);
            }
            OnPingUpdated?.Invoke (Ping);
        }

        /// <summary>
        /// Asks the room server for a voice grant: a short-lived (~30 s), single-use credential signed by the node that
        /// proves this player is in this room. SyncVerse Voice Pro exchanges it for a voice token. Joined players only.
        /// <paramref name="onResult"/> runs once on the main thread with the grant, or with null when the server issues
        /// none (Unavailable, an older server answering InvalidMessage, not joined, disconnected) or does not answer
        /// within <paramref name="timeoutSeconds"/>. Never cache a grant: ask again whenever you need a new one.
        /// </summary>
        public void RequestVoiceGrant (Action<string> onResult, float timeoutSeconds = 3f) {
            if (onResult == null) throw new ArgumentNullException (nameof (onResult));
            if (client == null || State != RoomState.Joined) {
                SyncVerseLog.Warning ("Room: RequestVoiceGrant requires being joined");
                onResult (null);
                return;
            }
            uint id = ++nextVoiceGrantId;
            if (id == 0) id = ++nextVoiceGrantId;
            voiceGrants[id] = new PendingVoiceGrant { Callback = onResult, Deadline = Now + Mathf.Max (0.1f, timeoutSeconds) };
            Send (VoiceGrantRequest.Encode (LocalPlayer.Id, id));
        }

        void HandleVoiceGrant (VoiceGrantResponse res) {
            if (!voiceGrants.TryGetValue (res.RequestId, out var pending)) return;
            voiceGrants.Remove (res.RequestId);
            bool ok = res.Status == VoiceGrantStatus.Ok && !string.IsNullOrEmpty (res.Grant);
            if (!ok) SyncVerseLog.Info ($"Room: no voice grant ({res.Status})");
            pending.Callback (ok ? res.Grant : null);
        }

        void ExpireVoiceGrants () {
            float now = Now;
            List<uint> expired = null;
            foreach (var pair in voiceGrants) if (now >= pair.Value.Deadline) (expired ??= new List<uint> ()).Add (pair.Key);
            if (expired == null) return;
            foreach (var id in expired) {
                var pending = voiceGrants[id];
                voiceGrants.Remove (id);
                SyncVerseLog.Info ("Room: voice grant request timed out");
                InvokeVoiceGrant (pending, null);
            }
        }

        /// <summary>Answers every outstanding grant request with null (disconnect, or a server that does not know the message).</summary>
        void FailVoiceGrants () {
            if (voiceGrants.Count == 0) return;
            var all = new List<PendingVoiceGrant> (voiceGrants.Values);
            voiceGrants.Clear ();
            foreach (var pending in all) InvokeVoiceGrant (pending, null);
        }

        static void InvokeVoiceGrant (PendingVoiceGrant pending, string grant) {
            try {
                pending.Callback (grant);
            } catch (Exception ex) {
                Debug.LogException (ex);
            }
        }

        bool RequireJoined (string what) {
            if (State == RoomState.Joined) return true;
            SyncVerseLog.Error ($"Room: {what} requires being joined");
            return false;
        }

        // ---- props / options -------------------------------------------------------

        internal void SetPlayerProps (StringDictionary delta) {
            if (!RequireJoined ("SetPlayerProps") || delta == null || delta.Count == 0) return;
            LocalPlayer.Props.Merge (delta);
            Send (PropsRequest.Encode (RoomMessageType.UpdateMyProps, LocalPlayer.Id, delta));
            OnPlayerPropsChanged?.Invoke (LocalPlayer, delta);
        }

        /// <summary>Master client only. Empty-string values delete.</summary>
        public void SetCustomProperties (StringDictionary delta) {
            if (!RequireJoined ("SetCustomProperties") || delta == null || delta.Count == 0) return;
            if (!IsMasterClient) { SyncVerseLog.Error ("Room: only the master client can set room properties"); return; }
            Props.Merge (delta);
            Send (PropsRequest.Encode (RoomMessageType.SetRoomProps, LocalPlayer.Id, delta));
            OnRoomPropsChanged?.Invoke (delta);
        }

        /// <summary>Master client only. Shown in the lobby. Empty-string values delete.</summary>
        public void SetPublicProperties (StringDictionary delta) {
            if (!RequireJoined ("SetPublicProperties") || delta == null || delta.Count == 0) return;
            if (!IsMasterClient) { SyncVerseLog.Error ("Room: only the master client can set public properties"); return; }
            PublicProps.Merge (delta);
            Send (PropsRequest.Encode (RoomMessageType.SetRoomPublicProps, LocalPlayer.Id, delta));
            OnRoomPublicPropsChanged?.Invoke (delta);
        }

        /// <summary>
        /// Master client only (server 0.3.0+, check <see cref="SyncVerseMaster.HasFeature"/>("kickPlayer")): removes a player.
        /// They get <see cref="OnKickedByMaster"/> with <paramref name="reason"/> (game-defined, 0 = none), their socket is
        /// closed, and the room refuses their rejoin for the server's KICK_BAN_MS (default 10 min). Everyone else sees
        /// <see cref="OnPlayerLeft"/>. Older servers answer ErrorEvent(InvalidMessage) (see <see cref="OnError"/>).
        /// </summary>
        public void KickPlayer (Player player, byte reason = 0) {
            if (!RequireJoined ("KickPlayer") || player == null) return;
            if (!IsMasterClient) { SyncVerseLog.Error ("Room: only the master client can kick players"); return; }
            if (player == LocalPlayer) { SyncVerseLog.Error ("Room: the master client cannot kick itself; use Leave"); return; }
            Send (KickPlayerRequest.Encode (LocalPlayer.Id, player.Id, reason));
        }

        /// <summary>
        /// Master client only (server 0.3.0+, feature "setMasterClient"): makes <paramref name="player"/> the master client.
        /// <see cref="OnMasterClientChanged"/> fires on every client, this one included, when the server confirms.
        /// Does nothing (logs an error) when the server does not advertise the feature, or when the target is reconnecting
        /// (<see cref="Player.IsConnected"/> false; the server would answer InvalidTarget).
        /// </summary>
        public void SetMasterClient (Player player) {
            if (!RequireJoined ("SetMasterClient") || player == null) return;
            if (!HasFeature ("setMasterClient")) { SyncVerseLog.Error ("Room: this server does not support SetMasterClient"); return; }
            if (!IsMasterClient) { SyncVerseLog.Error ("Room: only the master client can choose a new master client"); return; }
            if (player == LocalPlayer) return;
            if (!player.IsConnected) { SyncVerseLog.Error ($"Room: {player} is reconnecting and cannot become master client"); return; }
            Send (SetMasterClientRequest.Encode (LocalPlayer.Id, player.Id));
        }

        // ---- server-held tokens (CONTRACT §2.15) -------------------------------------

        /// <summary>Holder id meaning "whoever is master client" (bots it runs, told apart by the holder key).</summary>
        public const ushort TokenHolderMaster = TokenEvent.HolderMaster;

        /// <summary>
        /// Master client only, feature "token": creates or re-arms token <paramref name="tokenId"/>. <paramref name="deadlineServerMs"/>
        /// is on <see cref="ServerTimeMs"/> (0 = disarmed). A pass that arrives less than <paramref name="catchGraceMs"/> before
        /// the deadline moves it out by the missing time, at most <paramref name="maxExtendMs"/> in total per arm.
        /// Returns false when not sent; the server's answer comes as <see cref="OnTokenEvent"/> (Set, or Rejected to you).
        /// </summary>
        public bool TokenSet (ushort tokenId, ushort holderId, string holderKey, uint deadlineServerMs, ushort catchGraceMs, ushort maxExtendMs) {
            if (!RequireToken ("TokenSet")) return false;
            if (!IsMasterClient) { SyncVerseLog.Error ("Room: only the master client can set tokens"); return false; }
            Send (TokenSetRequest.Encode (LocalPlayer.Id, tokenId, holderId, holderKey, deadlineServerMs, catchGraceMs, maxExtendMs));
            return true;
        }

        /// <summary>Master client only: deletes the token (<see cref="TokenEventKind.Removed"/>).</summary>
        public bool TokenRemove (ushort tokenId) {
            return TokenSet (tokenId, 0, string.Empty, 0, 0, 0);
        }

        /// <summary>
        /// Passes the token you hold (or, as master client, one held by <see cref="TokenHolderMaster"/>) to
        /// <paramref name="toPlayerId"/> / <paramref name="toKey"/>. <paramref name="fromKey"/> must equal the current holder key.
        /// The server alone decides: <see cref="OnTokenEvent"/> Pass for everyone, or Rejected to you (too late, not yours, ...).
        /// </summary>
        public bool TokenPass (ushort tokenId, string fromKey, ushort toPlayerId, string toKey) {
            if (!RequireToken ("TokenPass")) return false;
            Send (TokenPassRequest.Encode (LocalPlayer.Id, tokenId, fromKey, toPlayerId, toKey));
            return true;
        }

        bool RequireToken (string what) {
            if (!RequireJoined (what)) return false;
            if (HasFeature ("token")) return true;
            SyncVerseLog.Error ($"Room: {what}: this server has no server-held tokens (feature \"token\")");
            return false;
        }

        void HandleTokenEvent (TokenEvent e) {
            Heard (e.ServerTime);
            // Every token event while filtering marks the token as live, so the deferred reconcile keeps tokens set since.
            if (snapshot.Filtering && e.Kind != TokenEventKind.Removed && e.Kind != TokenEventKind.Rejected) snapshot.SeenTokens.Add (e.TokenId);
            if (e.Kind == TokenEventKind.Pass) HeardFrom (e.OwnerId);
            tokens.TryGetValue (e.TokenId, out var t);
            switch (e.Kind) {
                case TokenEventKind.Removed:
                    tokens.Remove (e.TokenId);
                    break;
                case TokenEventKind.Rejected:
                    // Carries the token's current state, unless the token does not exist.
                    if (t != null) Apply (t, e);
                    break;
                default:
                    if (t == null) tokens[e.TokenId] = t = new TokenState { TokenId = e.TokenId };
                    Apply (t, e);
                    break;
            }
            OnTokenEvent?.Invoke (e);
        }

        static void Apply (TokenState t, TokenEvent e) {
            t.HolderId = e.HolderId;
            t.HolderKey = e.HolderKey ?? string.Empty;
            t.Deadline = e.Deadline;
        }

        void HandleRtt (PlayerRttEvent e) {
            foreach (var r in e.Rtts) {
                var player = GetPlayer (r.PlayerId);
                if (player != null) player.ServerRtt = r.RttMs;
            }
            OnPlayerRttUpdated?.Invoke ();
        }

        void HandlePlayerConnection (PlayerConnectionEvent e) {
            if (e.PlayerId == LocalPlayer.Id && LocalPlayer.Id != 0) {
                if (e.State != PlayerConnectionState.Resumed) return;
                switch (snapshot.OwnResumed ()) {
                    case ResumeSnapshot.Close.Complete: FinishResume (true); break;
                    case ResumeSnapshot.Close.Late:
                        Reconcile ("our Resumed event came after the fallback closed the snapshot");
                        break;
                    default:
                        SyncVerseLog.Warning ($"Room: Resumed event for us while not resuming (resuming={IsResuming}); ignoring it");
                        break;
                }
                return;
            }
            var player = GetPlayer (e.PlayerId);
            if (player == null) return;
            bool connected = e.State == PlayerConnectionState.Resumed;
            if (connected) suspendedAt.Remove (player.Id);
            else suspendedAt[player.Id] = Now;
            if (player.IsConnected == connected) return;
            player.IsConnected = connected;
            if (!connected) player.ServerRtt = -1;
            OnPlayerConnectionChanged?.Invoke (player, connected);
        }

        /// <summary>Master client only.</summary>
        public void SetOptions (bool isOpen, bool isVisible) {
            if (!RequireJoined ("SetOptions")) return;
            if (!IsMasterClient) { SyncVerseLog.Error ("Room: only the master client can set room options"); return; }
            IsOpen = isOpen;
            IsVisible = isVisible;
            Send (SetRoomOptionsRequest.Encode (LocalPlayer.Id, isOpen, isVisible));
            OnRoomOptionsChanged?.Invoke ();
        }

        // ---- views -----------------------------------------------------------------

        /// <summary>
        /// Spawns a prefab from Resources for everyone. The local player owns it. Returns the local instance.
        /// </summary>
        public GameObject Instantiate (string prefabName, Vector3 position, Quaternion rotation, OwnershipMode ownership = OwnershipMode.Fixed, byte[] data = null) {
            if (!RequireJoined ("Instantiate")) return null;
            var prefab = Resources.Load<GameObject> (prefabName);
            if (prefab == null) { SyncVerseLog.Error ($"Room: prefab '{prefabName}' not found in Resources"); return null; }
            if (prefab.GetComponent<SyncVerseView> () == null) { SyncVerseLog.Error ($"Room: prefab '{prefabName}' has no SyncVerseView"); return null; }

            uint viewId = ViewIds.Make (LocalPlayer.Id, nextViewIndex++);
            var dataSeg = data == null ? default : new ArraySegment<byte> (data);
            var go = Spawn (prefab, position, rotation, viewId, LocalPlayer, ownership, data, prefabName);
            if (IsResuming) spawnedWhileResuming.Add (viewId);
            Send (InstantiateMessage.Encode (LocalPlayer.Id, viewId, ownership, prefabName, position, rotation, dataSeg));
            return go;
        }

        GameObject Spawn (GameObject prefab, Vector3 position, Quaternion rotation, uint viewId, Player owner, OwnershipMode mode, byte[] data, string prefabName) {
            // Instantiate inactive so Awake/Start see a fully set-up view.
            bool wasActive = prefab.activeSelf;
            prefab.SetActive (false);
            GameObject go;
            try {
                go = UnityEngine.Object.Instantiate (prefab, position, rotation);
            } finally {
                prefab.SetActive (wasActive);
            }
            var view = go.GetComponent<SyncVerseView> ();
            view.Setup (this, viewId, owner, mode, data, prefabName);
            views[viewId] = view;
            go.SetActive (wasActive);
            OnViewInstantiated?.Invoke (view);
            return go;
        }

        /// <summary>Destroys a networked object for everyone. Owner or master client only.</summary>
        public void Destroy (GameObject go) {
            if (go == null) return;
            var view = go.GetComponent<SyncVerseView> ();
            if (view == null) { SyncVerseLog.Error ("Room: Destroy() needs a GameObject with a SyncVerseView"); return; }
            Destroy (view);
        }

        public void Destroy (SyncVerseView view) {
            if (view == null || !RequireJoined ("Destroy")) return;
            if (view.IsSceneView) { SyncVerseLog.Error ("Room: scene views cannot be destroyed over the network"); return; }
            if (!view.IsMine && !IsMasterClient) { SyncVerseLog.Error ("Room: only the owner or master client can destroy a view"); return; }
            Send (ViewMessage.EncodeDestroy (LocalPlayer.Id, view.ViewId));
            views.Remove (view.ViewId);
            DestroyLocally (view);
        }

        void DestroyLocally (SyncVerseView view) {
            view.MarkDestroyedByNetwork ();
            OnViewDestroyed?.Invoke (view);
            if (view != null && view.gameObject != null) UnityEngine.Object.Destroy (view.gameObject);
        }

        /// <summary>Called by a scene view when it becomes active, and on connect for the ones already there.</summary>
        internal void RegisterSceneView (SyncVerseView view) {
            if (view == null || !view.IsSceneView) return;
            if (views.TryGetValue (view.ViewId, out var existing) && existing != view && existing != null) {
                SyncVerseLog.Error ($"Room: duplicate scene view id {ViewIds.Index (view.ViewId)} on '{view.name}' and '{existing.name}'");
                return;
            }
            views[view.ViewId] = view;
            view.AttachScene (this);
        }

        /// <summary>Called by a view's OnDestroy. Sends Destroy if we own it and the network didn't destroy it.</summary>
        internal void HandleViewDestroyed (SyncVerseView view, bool byNetwork) {
            if (view == null) return;
            if (views.TryGetValue (view.ViewId, out var current) && current == view) views.Remove (view.ViewId);
            if (byNetwork || view.IsSceneView || State != RoomState.Joined) return;
            if (view.IsMine) Send (ViewMessage.EncodeDestroy (LocalPlayer.Id, view.ViewId));
        }

        internal void SendViewState (SyncVerseView view, bool reliable, ArraySegment<byte> payload) {
            if (State != RoomState.Joined || IsResuming) return;
            var frame = ViewMessage.Encode (reliable ? RoomMessageType.Reliable : RoomMessageType.Unreliable, LocalPlayer.Id, view.ViewId, payload);
            // Each frame takes exactly one path: the side channel when it is up and the frame fits, else the WebSocket.
            if (!reliable && datagrams != null && datagrams.TrySend (frame)) return;
            Send (frame);
        }

        void StartDatagrams () {
            StopDatagrams ();
            if (!UseDatagrams) return;
            datagrams = new DatagramLink (DatagramConnector, Info.Server, (id) => Send (DatagramBindRequest.Encode (LocalPlayer.Id, id)), clock ?? (() => Time.realtimeSinceStartupAsDouble));
            datagrams.OnFrame += HandleData;
            datagrams.OnTransportChanged += (t, why) => OnTransportChanged?.Invoke (t, why);
            datagrams.Start ();
        }

        void StopDatagrams () {
            if (datagrams == null) return;
            var d = datagrams;
            datagrams = null;
            d.Stop ();
        }

        // ---- ownership -------------------------------------------------------------

        internal void TransferOwnership (SyncVerseView view, Player newOwner) {
            if (!RequireJoined ("TransferOwnership") || view == null || newOwner == null) return;
            if (view.IsSceneView) { SyncVerseLog.Error ("Room: scene views always belong to the master client"); return; }
            Send (TransferOwnershipRequest.Encode (LocalPlayer.Id, view.ViewId, newOwner.Id));
        }

        internal void RequestOwnership (SyncVerseView view) {
            if (!RequireJoined ("RequestOwnership") || view == null) return;
            if (view.IsSceneView) { SyncVerseLog.Error ("Room: scene views always belong to the master client"); return; }
            Send (RequestOwnershipRequest.Encode (LocalPlayer.Id, view.ViewId));
        }

        // ---- RPC -------------------------------------------------------------------

        internal void SendRpc (SyncVerseView view, RpcTarget target, string method, object[] args) {
            if (!RequireJoined ("RPC") || view == null) return;
            bool local = false;
            RoomMessageType type = RoomMessageType.ReliableRPC;
            RpcWireTarget wire = RpcWireTarget.Others;
            switch (target) {
                case RpcTarget.All: local = true; break;
                case RpcTarget.Others: break;
                case RpcTarget.AllViaServer: wire = RpcWireTarget.All; break;
                case RpcTarget.MasterClient:
                    if (IsMasterClient) { local = true; wire = RpcWireTarget.Others; type = RoomMessageType.Unknown; } // local only
                    else wire = RpcWireTarget.MasterClient;
                    break;
                case RpcTarget.AllBuffered: local = true; type = RoomMessageType.BufferedRPC; break;
                case RpcTarget.OthersBuffered: type = RoomMessageType.BufferedRPC; break;
                case RpcTarget.AllBufferedLast: local = true; type = RoomMessageType.LastBufferedRPC; break;
                case RpcTarget.OthersBufferedLast: type = RoomMessageType.LastBufferedRPC; break;
            }
            if (type != RoomMessageType.Unknown) Send (RpcMessage.Encode (type, LocalPlayer.Id, view.ViewId, wire, 0, method, args));
            if (local) RpcDispatcher.Invoke (view, method, args, new SyncVerseMessageInfo (LocalPlayer, view, Time.time));
        }

        internal void SendRpc (SyncVerseView view, Player target, string method, object[] args) {
            if (!RequireJoined ("RPC") || view == null || target == null) return;
            if (target == LocalPlayer) {
                RpcDispatcher.Invoke (view, method, args, new SyncVerseMessageInfo (LocalPlayer, view, Time.time));
                return;
            }
            Send (RpcMessage.Encode (RoomMessageType.ReliableRPC, LocalPlayer.Id, view.ViewId, RpcWireTarget.Player, target.Id, method, args));
        }

        // ---- receiving -------------------------------------------------------------

        void HandleData (ArraySegment<byte> data) {
            snapshot.Frame (Now);
            RoomMessage msg;
            try {
                msg = RoomMessage.Decode (data);
            } catch (Exception ex) {
                SyncVerseLog.Error ($"Room: malformed frame ({data.Count} bytes): {ex.Message}");
                return;
            }
            try {
                Dispatch (msg);
            } catch (Exception ex) {
                if (opener != null) throw; // tests see the real failure (Debug.LogException needs the engine)
                LogException (ex);
            }
        }

        Player GetPlayer (ushort id) {
            return players.TryGetValue (id, out var p) ? p : null;
        }

        void Dispatch (RoomMessage msg) {
            switch (msg) {
                case PongResponse pong: HandlePong (pong); return;
                case VoiceGrantResponse grant: HandleVoiceGrant (grant); return;
                case DatagramBindResponse bind: datagrams?.HandleBindResponse (bind); return;
                case JoinAsPlayerResponse res: HandleJoinResponse (res); return;
                case ResumeResponse res: HandleResumeResponse (res); return;
                case PlayerConnectionEvent e: HandlePlayerConnection (e); return;
                case TokenEvent e: HandleTokenEvent (e); return;
                case PlayerRttEvent e: HandleRtt (e); return;
                case PlayerJoinedEvent e: HandlePlayerJoined (e); return;
                case PlayerLeftEvent e: HandlePlayerLeft (e); return;
                case PropsUpdatedEvent e: HandlePropsUpdated (e); return;
                case MasterClientChangedEvent e:
                    snapshot.MasterChanged ();
                    HandleMasterChanged (e.NewMasterId);
                    return;
                case RoomOptionsChangedEvent e:
                    IsOpen = e.IsOpen;
                    IsVisible = e.IsVisible;
                    OnRoomOptionsChanged?.Invoke ();
                    return;
                case OwnershipChangedEvent e: HandleOwnershipChanged (e); return;
                case OwnershipRequestedEvent e:
                    if (views.TryGetValue (e.ViewId, out var requested)) OnOwnershipRequested?.Invoke (requested, GetPlayer (e.RequesterId));
                    return;
                case ErrorEvent e:
                    HandleError (e);
                    return;
                case KickedEvent e:
                    kickedOut = true;
                    SyncVerseLog.Warning ($"Room: kicked by the master client (reason {e.Reason}, rejoin blocked {e.RejoinBlockedSeconds} s)");
                    OnKickedByMaster?.Invoke (GetPlayer (e.KickerId), e.Reason, e.RejoinBlockedSeconds);
                    return;
                case InstantiateMessage e: HandleInstantiate (e); return;
                case RpcMessage e: HandleRpc (e); return;
                case ViewMessage e: HandleViewMessage (e); return;
                default:
                    SyncVerseLog.Verbose ($"Room: unhandled message {msg.Type}");
                    return;
            }
        }

        void HandleError (ErrorEvent e) {
            // A server without the side channel answers DatagramBindRequest with InvalidMessage "Unknown message type 13";
            // NotJoined can answer it too. Either way the room stays on the WebSocket; it is not an error for the game.
            if (datagrams != null && datagrams.IsBindPending && IsBindRefusal (e, voiceGrants.Count > 0)) {
                datagrams.HandleBindRefused (e.Code == RoomErrorCode.NotJoined ? "not joined" : "unsupported by server");
                return;
            }
            // Errors carry no request id. While a voice grant is outstanding, InvalidMessage ("Unknown message type 10"
            // from a server without voice grants) or NotJoined answers it: resolve with null so the caller falls back.
            if (voiceGrants.Count > 0 && (e.Code == RoomErrorCode.InvalidMessage || e.Code == RoomErrorCode.NotJoined)) {
                SyncVerseLog.Info ($"Room: no voice grant ({e.Code}: {e.Message})");
                FailVoiceGrants ();
                OnError?.Invoke (e.Code, e.Message);
                return;
            }
            switch (e.Code) {
                case RoomErrorCode.Kicked:
                    kickedOut = true;
                    LastError = e.Code;
                    LastErrorMessage = e.Message;
                    SyncVerseLog.Warning ($"Room: kicked: {e.Message}");
                    OnKicked?.Invoke (e.Message);
                    break;
                case RoomErrorCode.RateLimited:
                    SyncVerseLog.Warning ($"Room: rate limited: {e.Message}");
                    break;
                default:
                    SyncVerseLog.Error ($"Room: server error {e.Code}: {e.Message}");
                    break;
            }
            OnError?.Invoke (e.Code, e.Message);
        }

        /// <summary>True when <paramref name="e"/> answers a DatagramBindRequest (not a voice grant also waiting).</summary>
        internal static bool IsBindRefusal (ErrorEvent e, bool voiceGrantPending) {
            if (e.Code == RoomErrorCode.InvalidMessage) return e.Message != null && e.Message.TrimEnd ().EndsWith ("type 13");
            return e.Code == RoomErrorCode.NotJoined && !voiceGrantPending;
        }

        void HandleJoinResponse (JoinAsPlayerResponse res) {
            if (State == RoomState.Joined) {
                // Duplicate request (Join called twice); the server answers AlreadyJoined. Keep our joined state.
                SyncVerseLog.Warning ($"Room: ignoring join response {res.Status} while already joined");
                return;
            }
            if (State != RoomState.Joining) {
                SyncVerseLog.Warning ($"Room: unexpected join response {res.Status} in state {State}");
                return;
            }
            if (res.Status != JoinAsPlayerResponseStatus.Success) {
                State = RoomState.Connected;
                pendingNickName = null;
                SyncVerseLog.Warning ($"Room: join failed: {res.Status}");
                OnJoinFailed?.Invoke (res.Status);
                return;
            }
            LocalPlayer.Id = res.PlayerId;
            LocalPlayer.NickName = pendingNickName;
            LocalPlayer.Props.Clear ();
            LocalPlayer.Props.Merge (pendingProps);
            pendingNickName = null;
            players[LocalPlayer.Id] = LocalPlayer;
            Props.Clear ();
            Props.Merge (res.Props);
            PublicProps.Clear ();
            PublicProps.Merge (res.PublicProps);
            IsOpen = res.IsOpen;
            IsVisible = res.IsVisible;
            MasterClient = GetPlayer (res.MasterClientId);
            Info.PlayerCount = players.Count;
            if (res.Extra != null) {
                features = new HashSet<string> (res.Extra.Features);
                resumeCredential = res.Extra.ResumeCredential;
                resumeWindowMs = string.IsNullOrEmpty (resumeCredential) ? 0 : res.Extra.ResumeWindowMs;
            } else {
                resumeCredential = string.Empty;
                resumeWindowMs = 0;
            }
            State = RoomState.Joined;
            SyncVerseLog.Info ($"Room: joined as {LocalPlayer}, master is {MasterClient}");
            OnJoined?.Invoke ();
            if (State == RoomState.Joined) StartDatagrams ();
        }

        void HandlePlayerJoined (PlayerJoinedEvent e) {
            if (snapshot.Filtering) {
                snapshot.SeenPlayers.Add (e.OwnerId);
                var known = GetPlayer (e.OwnerId);
                if (known != null) {
                    var delta = new StringDictionary ();
                    foreach (var pair in e.Props) if (!known.Props.TryGetValue (pair.Key, out var old) || old != pair.Value) delta[pair.Key] = pair.Value;
                    foreach (var pair in known.Props) if (!e.Props.ContainsKey (pair.Key)) delta[pair.Key] = string.Empty;
                    // Away before our drop: the replay does not say whether they are back (see suspendedAt).
                    if (!known.IsConnected && !suspendedAt.ContainsKey (known.Id)) suspendedAt[known.Id] = Now;
                    if (delta.Count > 0) {
                        known.Props.Merge (delta);
                        OnPlayerPropsChanged?.Invoke (known, delta);
                    }
                    return;
                }
            }
            if (players.ContainsKey (e.OwnerId)) {
                SyncVerseLog.Warning ($"Room: player {e.OwnerId} joined twice?");
                return;
            }
            var player = new Player (this, e.OwnerId, e.Name, false);
            player.Props.Merge (e.Props);
            players[player.Id] = player;
            if (MasterClient == null && State != RoomState.Joined) MasterClient = player; // first known player, until the join response says otherwise
            Info.PlayerCount = players.Count;
            OnPlayerJoined?.Invoke (player);
        }

        void HandlePlayerLeft (PlayerLeftEvent e) {
            var player = GetPlayer (e.OwnerId);
            if (player == null || player == LocalPlayer) return;
            RemovePlayer (player);
        }

        void RemovePlayer (Player player) {
            players.Remove (player.Id);
            suspendedAt.Remove (player.Id);
            player.IsConnected = false;
            Info.PlayerCount = players.Count;
            // Views they still own go away (the server pruned them too).
            foreach (var view in new List<SyncVerseView> (views.Values)) {
                if (view == null || view.IsSceneView || view.Owner != player) continue;
                views.Remove (view.ViewId);
                DestroyLocally (view);
            }
            OnPlayerLeft?.Invoke (player);
        }

        void HandlePropsUpdated (PropsUpdatedEvent e) {
            switch (e.Type) {
                case RoomMessageType.PlayerPropsUpdatedEvent: {
                    var player = GetPlayer (e.OwnerId);
                    if (player == null) return;
                    player.Props.Merge (e.Props);
                    OnPlayerPropsChanged?.Invoke (player, e.Props);
                    return;
                }
                case RoomMessageType.RoomPropsUpdatedEvent:
                    Props.Merge (e.Props);
                    OnRoomPropsChanged?.Invoke (e.Props);
                    return;
                case RoomMessageType.RoomPublicPropsUpdatedEvent:
                    PublicProps.Merge (e.Props);
                    OnRoomPublicPropsChanged?.Invoke (e.Props);
                    return;
            }
        }

        void HandleMasterChanged (ushort newMasterId) {
            var master = GetPlayer (newMasterId);
            if (master == null) return;
            MasterClient = master;
            SyncVerseLog.Info ($"Room: master client is now {master}");
            OnMasterClientChanged?.Invoke (master);
        }

        void HandleOwnershipChanged (OwnershipChangedEvent e) {
            if (!views.TryGetValue (e.ViewId, out var view) || view == null) return;
            var previous = view.Owner;
            var owner = GetPlayer (e.NewOwnerId);
            view.SetOwner (owner, e.NewOwnerId);
            OnOwnershipChanged?.Invoke (view, previous, owner);
        }

        void HandleInstantiate (InstantiateMessage e) {
            if (snapshot.Filtering) {
                snapshot.SeenViews.Add (e.ViewId);
                if (views.TryGetValue (e.ViewId, out var existing) && existing != null) {
                    // Already here from before the drop: only the owner may have changed (header ownerId = current owner).
                    if (existing.OwnerId != e.OwnerId) {
                        var previous = existing.Owner;
                        var newOwner = e.OwnerId == LocalPlayer.Id ? LocalPlayer : GetPlayer (e.OwnerId);
                        existing.SetOwner (newOwner, e.OwnerId);
                        OnOwnershipChanged?.Invoke (existing, previous, newOwner);
                    }
                    return;
                }
            }
            if (views.ContainsKey (e.ViewId)) {
                SyncVerseLog.Warning ($"Room: view {e.ViewId} instantiated twice, ignoring");
                return;
            }
            var owner = GetPlayer (e.OwnerId);
            if (owner == LocalPlayer) return; // our own instantiate echoed? never happens, but be safe
            var prefab = Resources.Load<GameObject> (e.Prefab);
            if (prefab == null) { SyncVerseLog.Error ($"Room: prefab '{e.Prefab}' not found in Resources (instantiated by {e.OwnerId})"); return; }
            if (prefab.GetComponent<SyncVerseView> () == null) { SyncVerseLog.Error ($"Room: prefab '{e.Prefab}' has no SyncVerseView"); return; }
            byte[] data = null;
            if (e.Data.Count > 0) {
                data = new byte[e.Data.Count];
                Buffer.BlockCopy (e.Data.Array, e.Data.Offset, data, 0, e.Data.Count);
            }
            var go = Spawn (prefab, e.Position, e.Rotation, e.ViewId, owner, e.Mode, data, e.Prefab);
            if (owner == null) go.GetComponent<SyncVerseView> ().SetOwner (null, e.OwnerId);
        }

        void HandleViewMessage (ViewMessage e) {
            if (!views.TryGetValue (e.ViewId, out var view) || view == null) return;
            // The resume snapshot replays the last state of every view, ours included; ours is newer locally.
            if (snapshot.Filtering && view.IsMine && e.Type != RoomMessageType.Destroy) return;
            switch (e.Type) {
                case RoomMessageType.Destroy:
                    views.Remove (e.ViewId);
                    DestroyLocally (view);
                    return;
                case RoomMessageType.Unreliable:
                case RoomMessageType.Reliable:
                    HeardFrom (e.OwnerId);
                    view.ReceiveState (e.Payload, new SyncVerseMessageInfo (GetPlayer (e.OwnerId), view, Time.time));
                    return;
            }
        }

        void HandleRpc (RpcMessage e) {
            // Buffered RPCs in a resume snapshot for views we already had were applied before the drop.
            if (snapshot.DropsReplayedRpc (e.ViewId, e.IsBuffered)) return;
            if (!snapshot.Open) HeardFrom (e.OwnerId);
            if (!views.TryGetValue (e.ViewId, out var view) || view == null) {
                SyncVerseLog.Warning ($"Room: RPC '{e.Method}' for unknown view {e.ViewId}");
                return;
            }
            object[] args;
            try {
                args = e.ReadArgs ();
            } catch (Exception ex) {
                SyncVerseLog.Error ($"Room: bad RPC args for '{e.Method}': {ex.Message}");
                return;
            }
            var sender = e.OwnerId == LocalPlayer.Id && LocalPlayer.Id != 0 ? LocalPlayer : GetPlayer (e.OwnerId);
            RpcDispatcher.Invoke (view, e.Method, args, new SyncVerseMessageInfo (sender, view, Time.time));
        }
    }

    /// <summary>Opens a room socket; the callbacks fire on the main thread.</summary>
    internal delegate IRoomSocket SocketOpener (string url, Action onConnect, Action onDisconnect, Action<ArraySegment<byte>> onData);

    /// <summary>What the room needs from its socket (a seam so the replay rules are testable without a network).</summary>
    internal interface IRoomSocket {
        void Send (ArraySegment<byte> frame);
        /// <summary>Stops delivering events (the runner no longer pumps it).</summary>
        void Release ();
        void Disconnect ();
    }

    sealed class WebSocketLink : IRoomSocket {
        readonly SimpleWebClient c;

        WebSocketLink (SimpleWebClient c) { this.c = c; }

        public static IRoomSocket Open (string url, Action onConnect, Action onDisconnect, Action<ArraySegment<byte>> onData) {
            var tcp = new TcpConfig (noDelay: true, sendTimeout: 5000, receiveTimeout: 0);
            var c = SimpleWebClient.Create (Protocol.MaxFrameSize, 500, tcp);
            c.onConnect += onConnect;
            c.onDisconnect += onDisconnect;
            c.onData += onData;
            c.onError += (ex) => SyncVerseLog.Error ($"Room transport error: {ex.Message}");
            SyncVerseRunner.Register (c);
            c.Connect (new Uri (url));
            return new WebSocketLink (c);
        }

        public void Send (ArraySegment<byte> frame) => c.Send (frame);
        public void Release () => SyncVerseRunner.Unregister (c);
        public void Disconnect () => c.Disconnect ();
    }
}
