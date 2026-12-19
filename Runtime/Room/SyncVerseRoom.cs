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
        public uint ServerTimeMs => unchecked (NowMs + serverTimeOffset);
        public bool HasServerTime { get; private set; }
        uint serverTimeOffset;
        int bestRttMs;

        /// <summary>Local monotonic clock in ms (u32, wraps).</summary>
        public static uint NowMs => (uint) (Time.realtimeSinceStartupAsDouble * 1000.0);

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

        SimpleWebClient client;
        ushort nextViewIndex;
        string pendingNickName;
        StringDictionary pendingProps;

        internal SyncVerseRoom (RoomInfo info) {
            Info = info ?? throw new ArgumentNullException (nameof (info));
            LocalPlayer = new Player (this, 0, string.Empty, true);
            Current = this;
            Connect ();
        }

        void Connect () {
            State = RoomState.Connecting;
            var tcp = new TcpConfig (noDelay: true, sendTimeout: 5000, receiveTimeout: 0);
            client = SimpleWebClient.Create (Protocol.MaxFrameSize, 500, tcp);
            client.onConnect += HandleConnect;
            client.onDisconnect += HandleDisconnect;
            client.onData += HandleData;
            client.onError += (ex) => SyncVerseLog.Error ($"Room transport error: {ex.Message}");
            SyncVerseRunner.Register (client);
            SyncVerseLog.Info ($"Room: connecting to {Info.Server}{(string.IsNullOrEmpty (Info.Ticket) ? "" : " (with ticket)")}");
            client.Connect (new Uri (Info.ConnectUrl));
        }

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
            Send (JoinAsPlayerRequest.Encode (pendingNickName, pendingProps));
        }

        /// <summary>Leaves gracefully. The server closes the socket; <see cref="OnDisconnected"/> follows.</summary>
        public void Leave () {
            if (State == RoomState.Joined) Send (LeaveRequest.Encode (LocalPlayer.Id));
            else Disconnect ();
        }

        public void Disconnect () {
            if (client == null) return;
            var c = client;
            client = null;
            SyncVerseRunner.Unregister (c);
            c.Disconnect ();
            Cleanup ();
        }

        void HandleConnect () {
            State = RoomState.Connected;
            SyncVerseLog.Info ("Room: connected");
            SyncVerseRunner.OnTick -= Tick;
            SyncVerseRunner.OnTick += Tick;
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
            if (client != null) SyncVerseRunner.Unregister (client);
            client = null;
            Cleanup ();
            if (neverOpened) ExplainFailure (Info.ConnectUrl);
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
            SyncVerseRunner.OnTick -= Tick;
            StopDatagrams ();
            Ping = -1;
            HasServerTime = false;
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
            if (client == null) {
                SyncVerseLog.Warning ("Room: not connected, frame dropped");
                return;
            }
            client.Send (frame);
        }

        void Tick () {
            if (voiceGrants.Count > 0) ExpireVoiceGrants ();
            if (datagrams != null) {
                DatagramConnector.Pump ();
                datagrams?.Tick ();
            }
            if (client == null || State < RoomState.Connected || PingInterval <= 0f) return;
            if (Time.realtimeSinceStartup < nextPingAt) return;
            // A lost pong should not stall the probe forever; re-arm after two intervals.
            if (pingInFlight && Time.realtimeSinceStartup < nextPingAt + PingInterval) return;
            pingSentAt = NowMs;
            pingInFlight = true;
            nextPingAt = Time.realtimeSinceStartup + PingInterval;
            Send (PingRequest.Encode (LocalPlayer.Id, pingSentAt, SendRttInPings ? LastRoundTrip : -1));
        }

        void HandlePong (PongResponse pong) {
            if (!pingInFlight || pong.ClientTime != pingSentAt) return;
            pingInFlight = false;
            int rtt = (int) unchecked (NowMs - pong.ClientTime);
            if (rtt < 0 || rtt > 60_000) return;
            LastRoundTrip = rtt;
            Ping = Ping < 0 ? rtt : Mathf.RoundToInt (Ping * 0.7f + rtt * 0.3f);

            // Server "now" ≈ its stamp plus half the trip back. The sample with the smallest round trip has the
            // smallest asymmetry error, so prefer it (NTP style); let the bar creep up so a worse network still updates.
            uint estimate = unchecked (pong.ServerTime + (uint) (rtt / 2));
            uint offset = unchecked (estimate - NowMs);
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
            voiceGrants[id] = new PendingVoiceGrant { Callback = onResult, Deadline = Time.realtimeSinceStartup + Mathf.Max (0.1f, timeoutSeconds) };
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
            float now = Time.realtimeSinceStartup;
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
        /// </summary>
        public void SetMasterClient (Player player) {
            if (!RequireJoined ("SetMasterClient") || player == null) return;
            if (!IsMasterClient) { SyncVerseLog.Error ("Room: only the master client can choose a new master client"); return; }
            if (player == LocalPlayer) return;
            Send (SetMasterClientRequest.Encode (LocalPlayer.Id, player.Id));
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
            if (State != RoomState.Joined) return;
            var frame = ViewMessage.Encode (reliable ? RoomMessageType.Reliable : RoomMessageType.Unreliable, LocalPlayer.Id, view.ViewId, payload);
            // Each frame takes exactly one path: the side channel when it is up and the frame fits, else the WebSocket.
            if (!reliable && datagrams != null && datagrams.TrySend (frame)) return;
            Send (frame);
        }

        void StartDatagrams () {
            StopDatagrams ();
            if (!UseDatagrams) return;
            datagrams = new DatagramLink (DatagramConnector, Info.Server, (id) => Send (DatagramBindRequest.Encode (LocalPlayer.Id, id)), () => Time.realtimeSinceStartupAsDouble);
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

        /// <summary>
        /// The server relays <see cref="Delivery.Fast"/> RPCs (UnreliableRPC 0x38, Welcome feature "unreliableRpc", server
        /// 0.6.0+). Set from the Welcome by <see cref="SyncVerseMaster.ConnectToRoom"/>; false sends Fast RPCs reliable.
        /// </summary>
        public bool FastRpcSupported;

        internal void SendRpc (SyncVerseView view, RpcTarget target, string method, object[] args, Delivery delivery = Delivery.Reliable) {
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
            if (type == RoomMessageType.ReliableRPC) SendRpcFrame (RpcMessage.Encode (FastType (delivery), LocalPlayer.Id, view.ViewId, wire, 0, method, args));
            else if (type != RoomMessageType.Unknown) Send (RpcMessage.Encode (type, LocalPlayer.Id, view.ViewId, wire, 0, method, args));
            if (local) RpcDispatcher.Invoke (view, method, args, new SyncVerseMessageInfo (LocalPlayer, view, Time.time));
        }

        internal void SendRpc (SyncVerseView view, Player target, string method, object[] args, Delivery delivery = Delivery.Reliable) {
            if (!RequireJoined ("RPC") || view == null || target == null) return;
            if (target == LocalPlayer) {
                RpcDispatcher.Invoke (view, method, args, new SyncVerseMessageInfo (LocalPlayer, view, Time.time));
                return;
            }
            SendRpcFrame (RpcMessage.Encode (FastType (delivery), LocalPlayer.Id, view.ViewId, RpcWireTarget.Player, target.Id, method, args));
        }

        /// <summary>UnreliableRPC for <see cref="Delivery.Fast"/> when the server relays it, else ReliableRPC.</summary>
        RoomMessageType FastType (Delivery delivery) {
            return delivery == Delivery.Fast && FastRpcSupported ? RoomMessageType.UnreliableRPC : RoomMessageType.ReliableRPC;
        }

        /// <summary>A fast RPC takes the side channel when it is up and the frame fits (one path per frame), else the WebSocket.</summary>
        void SendRpcFrame (ArraySegment<byte> frame) {
            bool fast = frame.Array[frame.Offset] == (byte) RoomMessageType.UnreliableRPC;
            if (fast && datagrams != null && datagrams.TrySend (frame)) return;
            Send (frame);
        }

        // ---- receiving -------------------------------------------------------------

        void HandleData (ArraySegment<byte> data) {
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
                Debug.LogException (ex);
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
                case PlayerJoinedEvent e: HandlePlayerJoined (e); return;
                case PlayerLeftEvent e: HandlePlayerLeft (e); return;
                case PropsUpdatedEvent e: HandlePropsUpdated (e); return;
                case MasterClientChangedEvent e: HandleMasterChanged (e.NewMasterId); return;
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
            State = RoomState.Joined;
            SyncVerseLog.Info ($"Room: joined as {LocalPlayer}, master is {MasterClient}");
            OnJoined?.Invoke ();
            if (State == RoomState.Joined) StartDatagrams ();
        }

        void HandlePlayerJoined (PlayerJoinedEvent e) {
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
            if (player == null) return;
            players.Remove (e.OwnerId);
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
            switch (e.Type) {
                case RoomMessageType.Destroy:
                    views.Remove (e.ViewId);
                    DestroyLocally (view);
                    return;
                case RoomMessageType.Unreliable:
                case RoomMessageType.Reliable:
                    view.ReceiveState (e.Payload, new SyncVerseMessageInfo (GetPlayer (e.OwnerId), view, Time.time));
                    return;
            }
        }

        void HandleRpc (RpcMessage e) {
            if (!views.TryGetValue (e.ViewId, out var view) || view == null) {
                // A fast RPC can overtake its view's Instantiate (different channels); dropping it is the contract.
                if (e.IsFast) return;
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
}
