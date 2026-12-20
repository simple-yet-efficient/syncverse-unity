using System;
using System.Collections.Generic;
using System.Text;
using JamesFrowen.SimpleWeb;

namespace SyncVerse {
    /// <summary>
    /// Connection to the master server (<c>/master</c>): room directory and lobby.
    /// Every request takes a callback that fires on the main thread with the matching response (by request id).
    /// Use <see cref="ConnectToRoom"/> to move from a <see cref="RoomInfo"/> to a live <see cref="SyncVerseRoom"/>.
    /// </summary>
    public sealed class SyncVerseMaster {
        public string Url { get; private set; }
        public bool IsConnected { get; private set; }
        public bool InLobby { get; private set; }
        public int ServerProtocol { get; private set; }
        public string ServerVersion { get; private set; }
        /// <summary>
        /// Additive features the server announced in its Welcome (server 0.3.0+): "idleEvict", "kickPlayer", "setMasterClient".
        /// Empty for older servers. See <see cref="HasFeature"/>.
        /// </summary>
        public IReadOnlyList<string> Features { get; private set; } = Array.Empty<string> ();
        /// <summary>Did the server announce this feature (e.g. <c>"kickPlayer"</c>)? False before the Welcome and on older servers.</summary>
        public bool HasFeature (string feature) {
            foreach (var f in Features) if (f == feature) return true;
            return false;
        }
        /// <summary>Region announced by the server (cloud), else null.</summary>
        public string Region { get; private set; }

        /// <summary>
        /// Access token sent on the next cloud connect (projects with "require token" on). Minted by your backend with
        /// a project API key (see @syncverse/server-sdk). Ignored by self-hosted servers.
        /// </summary>
        public string AuthToken { get; set; }

        /// <summary>
        /// Optional: called before every cloud connect to fetch a fresh token (e.g. from your backend). Invoke the
        /// callback with the token (null / empty = connect without one); the connection proceeds when it is called.
        /// </summary>
        public Action<Action<string>> TokenProvider { get; set; }

        /// <summary>Why the last connection was refused by the server (cloud), or null.</summary>
        public ConnectError LastError { get; private set; }

        readonly List<RoomInfo> rooms = new List<RoomInfo> ();
        /// <summary>Lobby cache. Filled by <see cref="JoinLobby"/> and kept current by lobby events.</summary>
        public IReadOnlyList<RoomInfo> Rooms => rooms;

        public event Action OnConnected;
        public event Action OnDisconnected;
        /// <summary>Connection refused, or protocol mismatch with the server. Not followed by OnDisconnected.</summary>
        public event Action<string> OnConnectFailed;
        /// <summary>The server refused the connection with a reason (bad App ID, token, origin, quota...). Fires before OnConnectFailed.</summary>
        public event Action<ConnectErrorCode, string> OnConnectRejected;
        public event Action<IReadOnlyList<RoomInfo>> OnRoomListUpdated;
        public event Action<RoomInfo> OnRoomAdded;
        public event Action<RoomInfo> OnRoomRemoved;
        public event Action<RoomInfo> OnRoomUpdated;

        SimpleWebClient client;
        readonly Dictionary<int, Action<MasterMessage>> pending = new Dictionary<int, Action<MasterMessage>> ();
        int nextReqId = 1;
        bool welcomed;
        bool rejected;
        bool connecting;
        /// <summary>Incremented per connect attempt so a late /check answer cannot report on a newer connection.</summary>
        int attempt;

        /// <summary>The master that most recently started connecting, for the editor diagnostics panel (internal, read-only).</summary>
        internal static SyncVerseMaster Latest { get; private set; }
        /// <summary>Each Play session starts with no Latest (also with domain reload off), so an edit-mode or earlier master never shows.</summary>
        [UnityEngine.RuntimeInitializeOnLoadMethod (UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetLatest () => Latest = null;
        /// <summary>Drops <paramref name="master"/> as Latest (the setup wizard's test connection, when the test ends).</summary>
        internal static void ForgetLatest (SyncVerseMaster master) {
            if (Latest == master) Latest = null;
        }
        /// <summary>A connect attempt is in flight (socket opening, Welcome pending, or waiting for the token provider).</summary>
        internal bool IsConnecting => !IsConnected && (connecting || client != null);
        /// <summary>This master reached the Welcome at least once.</summary>
        internal bool WasConnected { get; private set; }
        /// <summary><see cref="UnityEngine.Time.realtimeSinceStartup"/> when the current attempt started.</summary>
        internal float AttemptStartedAt { get; private set; }

        // ---- connection ----------------------------------------------------------

        /// <summary>Connects using the <see cref="SyncVerseSettings"/> asset (Resources/SyncVerseSettings): cloud App ID or self-hosted URL.</summary>
        public void Connect () {
            Connect (SyncVerseSettings.Load ());
        }

        public void Connect (SyncVerseSettings settings) {
            if (settings == null) throw new ArgumentNullException (nameof (settings));
            SyncVerseLog.Level = settings.LogLevel;
            SyncVerseRoom.UseDatagramsByDefault = settings.UseDatagrams;
            SyncVerseRoom.NativeWebRtcByDefault = settings.NativeWebRtc;
            if (settings.Mode == SyncVerseConnectMode.Cloud) {
                ConnectCloud (settings.AppId, null, settings.CloudUrl, settings.Region);
            } else {
                Connect (settings.ServerUrl);
            }
        }

        /// <summary>
        /// Connects to SyncVerse Cloud with an App ID. <paramref name="token"/> overrides <see cref="AuthToken"/>; when both
        /// are empty and a <see cref="TokenProvider"/> is set, it is asked first.
        /// </summary>
        public void ConnectCloud (string appId, string token = null, string cloudUrl = null, string region = null) {
            if (client != null || connecting) {
                SyncVerseLog.Warning ("Master: already connected or connecting; call Disconnect() first");
                return;
            }
            if (!SyncVerseSettings.IsValidAppId (appId)) SyncVerseLog.Warning ($"Master: App ID \"{appId}\" does not look like sv_app_...");
            string baseUrl = string.IsNullOrEmpty (cloudUrl) ? SyncVerseSettings.DefaultCloudUrl : cloudUrl;
            if (string.IsNullOrEmpty (token)) token = AuthToken;
            if (string.IsNullOrEmpty (token) && TokenProvider != null) {
                connecting = true;
                TokenProvider ((fetched) => {
                    connecting = false;
                    Open (BuildMasterUrl (baseUrl, appId, fetched, region));
                });
                return;
            }
            Open (BuildMasterUrl (baseUrl, appId, token, region));
        }

        /// <summary>Connects to a self-hosted server at <c>ws://host:port</c> (any path is replaced by <c>/master</c>). Missing scheme defaults to ws://.</summary>
        public void Connect (string url) {
            if (client != null || connecting) {
                SyncVerseLog.Warning ("Master: already connected or connecting; call Disconnect() first");
                return;
            }
            if (string.IsNullOrEmpty (url)) throw new ArgumentException ("url");
            Open (BuildMasterUrl (url, null, null, null));
        }

        /// <summary>
        /// Master endpoint for a base URL: path replaced by <c>/master</c>, query <c>protocol</c> plus <c>appId</c> / <c>token</c> /
        /// <c>region</c> when given (URL-escaped). Missing scheme defaults to ws://.
        /// </summary>
        public static string BuildMasterUrl (string baseUrl, string appId, string token, string region) {
            if (string.IsNullOrEmpty (baseUrl)) throw new ArgumentException ("baseUrl");
            if (!baseUrl.Contains ("://")) baseUrl = "ws://" + baseUrl;
            var builder = new UriBuilder (baseUrl) { Path = Protocol.MasterPath, Query = string.Empty, Fragment = string.Empty };
            string url = builder.Uri.GetLeftPart (UriPartial.Path);
            var query = new StringBuilder ();
            if (!string.IsNullOrEmpty (appId)) query.Append ("appId=").Append (Uri.EscapeDataString (appId)).Append ('&');
            if (!string.IsNullOrEmpty (token)) query.Append ("token=").Append (Uri.EscapeDataString (token)).Append ('&');
            if (!string.IsNullOrEmpty (region) && region != "auto") query.Append ("region=").Append (Uri.EscapeDataString (region)).Append ('&');
            query.Append ("protocol=").Append (Protocol.Version);
            return url + "?" + query;
        }

        /// <summary>The URL with any <c>token=</c> value replaced, for logs.</summary>
        public static string RedactToken (string url) {
            if (string.IsNullOrEmpty (url)) return url;
            int i = url.IndexOf ("token=", StringComparison.Ordinal);
            if (i < 0) return url;
            int end = url.IndexOf ('&', i);
            return url.Substring (0, i + 6) + "***" + (end < 0 ? string.Empty : url.Substring (end));
        }

        void Open (string url) {
            attempt++;
            Latest = this;
            AttemptStartedAt = UnityEngine.Time.realtimeSinceStartup;
            Url = url;
            welcomed = false;
            rejected = false;
            LastError = null;

            var tcp = new TcpConfig (noDelay: true, sendTimeout: 5000, receiveTimeout: 0);
            client = SimpleWebClient.Create (Protocol.MaxFrameSize, 500, tcp);
            client.onConnect += HandleConnect;
            client.onDisconnect += HandleDisconnect;
            client.onData += HandleData;
            client.onError += (ex) => SyncVerseLog.Error ($"Master transport error: {ex.Message}");
            SyncVerseRunner.Register (client);
            SyncVerseLog.Info ($"Master: connecting to {RedactToken (Url)}");
            client.Connect (new Uri (url));
        }

        public void Disconnect () {
            if (client == null) return;
            var c = client;
            client = null;
            SyncVerseRunner.Unregister (c);
            c.Disconnect ();
            if (IsConnected) {
                IsConnected = false;
                InLobby = false;
                FailPending ("disconnected");
                OnDisconnected?.Invoke ();
            }
        }

        void HandleConnect () {
            // Wait for the Welcome frame before reporting connected; it carries the protocol version.
        }

        void HandleDisconnect () {
            bool wasConnected = IsConnected;
            if (client != null) SyncVerseRunner.Unregister (client);
            client = null;
            IsConnected = false;
            InLobby = false;
            FailPending ("disconnected");
            if (rejected) return; // already reported (protocol mismatch)
            if (!wasConnected && !welcomed) {
                ExplainFailure (Url, attempt);
                return;
            }
            if (wasConnected) OnDisconnected?.Invoke ();
        }

        /// <summary>
        /// The handshake failed. Servers refuse before the upgrade with an HTTP error the transport cannot show us,
        /// so ask the server's /check endpoint for the reason. Only failed connects pay this request.
        /// </summary>
        void ExplainFailure (string url, int forAttempt) {
            ConnectDiagnostics.Check (url, (result) => {
                if (forAttempt != attempt) return; // a newer Connect() started meanwhile
                if (result.IsRefusal) {
                    LastError = new ConnectError (result.Code, result.Message);
                    SyncVerseLog.Error ($"Master: connection refused: {LastError}");
                    OnConnectRejected?.Invoke (result.Code, result.Message);
                    OnConnectFailed?.Invoke (LastError.ToString ());
                } else {
                    SyncVerseLog.Warning ($"Master: connection to {RedactToken (url)} failed ({(result.Ok ? "server accepts it now; transient failure" : result.Message)})");
                    OnConnectFailed?.Invoke ("connection failed");
                }
            });
        }

        void HandleData (ArraySegment<byte> data) {
            string json = Encoding.UTF8.GetString (data.Array, data.Offset, data.Count);
            MasterMessage msg;
            try {
                msg = MasterMessage.Parse (json);
            } catch (Exception ex) {
                SyncVerseLog.Error ($"Master: bad frame: {ex.Message}\n{json}");
                return;
            }
            if (msg == null) {
                SyncVerseLog.Warning ($"Master: unknown message: {json}");
                return;
            }
            if (msg is WelcomeMessage welcome) {
                HandleWelcome (welcome);
                return;
            }
            if (msg.ReqId.HasValue && pending.TryGetValue (msg.ReqId.Value, out var callback)) {
                pending.Remove (msg.ReqId.Value);
                if (msg is JoinLobbyResponse jl && jl.Success) InLobby = true;
                if (msg is LeaveLobbyResponse ll && ll.Success) InLobby = false;
                callback?.Invoke (msg);
                return;
            }
            switch (msg) {
                case RoomCreatedEvent e: HandleRoomAdded (e.Room); break;
                case RoomModifiedEvent e: HandleRoomModified (e.Room); break;
                case RoomDestroyedEvent e: HandleRoomRemoved (e.RoomId); break;
                default: SyncVerseLog.Verbose ($"Master: unhandled {msg.Type} (reqId {msg.ReqId})"); break;
            }
        }

        void HandleWelcome (WelcomeMessage welcome) {
            welcomed = true;
            ServerProtocol = welcome.Protocol;
            ServerVersion = welcome.ServerVersion;
            Features = welcome.Features ?? Array.Empty<string> ();
            Region = welcome.Region;
            if (welcome.Protocol != Protocol.Version) {
                string reason = $"protocol mismatch: client {Protocol.Version}, server {welcome.Protocol} (v{welcome.ServerVersion})";
                SyncVerseLog.Error ("Master: " + reason);
                rejected = true;
                LastError = new ConnectError (ConnectErrorCode.ProtocolMismatch, reason);
                OnConnectFailed?.Invoke (reason);
                Disconnect ();
                return;
            }
            IsConnected = true;
            WasConnected = true;
            SyncVerseLog.Info ($"Master: connected (server {welcome.ServerVersion}, protocol {welcome.Protocol})");
            OnConnected?.Invoke ();
        }

        // ---- requests ------------------------------------------------------------

        void Send<TResponse> (MasterMessage request, Action<TResponse> callback) where TResponse : MasterMessage {
            if (client == null || !IsConnected) {
                SyncVerseLog.Error ($"Master: not connected, cannot send {request.Type}");
                return;
            }
            int reqId = nextReqId++;
            request.ReqId = reqId;
            if (callback != null) {
                pending[reqId] = (msg) => {
                    if (msg is TResponse typed) callback (typed);
                    else if (msg != null) SyncVerseLog.Error ($"Master: expected {typeof (TResponse).Name} for reqId {reqId}, got {msg.Type}");
                };
            }
            var bytes = Encoding.UTF8.GetBytes (request.ToJson ());
            client.Send (new ArraySegment<byte> (bytes));
        }

        void FailPending (string reason) {
            if (pending.Count == 0) return;
            SyncVerseLog.Warning ($"Master: {pending.Count} pending request(s) dropped ({reason})");
            pending.Clear ();
        }

        public void CreateRoom (string roomName, RoomOptions options, Action<CreateRoomResponse> callback) {
            options = options ?? new RoomOptions ();
            Send (new CreateRoomRequest {
                RoomName = roomName,
                MaxPlayers = options.MaxPlayers,
                IsVisible = options.IsVisible,
                IsOpen = options.IsOpen,
                PublicProps = options.PublicProps,
            }, callback);
        }

        public void CreateRoom (string roomName, Action<CreateRoomResponse> callback) {
            CreateRoom (roomName, null, callback);
        }

        public void GetRoomById (string roomId, Action<GetRoomDataResponse> callback) {
            Send (new GetRoomDataRequest { RoomId = roomId }, callback);
        }

        public void GetRoomByName (string roomName, Action<GetRoomDataResponse> callback) {
            Send (new GetRoomDataRequest { RoomName = roomName }, callback);
        }

        public void ListRooms (Action<ListRoomsResponse> callback) {
            Send (new ListRoomsRequest (), callback);
        }

        public void JoinRandomRoom (Action<JoinRandomRoomResponse> callback) {
            Send (new JoinRandomRoomRequest (), callback);
        }

        /// <summary>Subscribes to lobby events and refreshes <see cref="Rooms"/>.</summary>
        public void JoinLobby (Action<JoinLobbyResponse> callback = null) {
            ListRooms ((res) => {
                rooms.Clear ();
                if (res.Rooms != null) rooms.AddRange (res.Rooms);
                OnRoomListUpdated?.Invoke (rooms);
            });
            Send (new JoinLobbyRequest (), callback);
        }

        public void LeaveLobby (Action<LeaveLobbyResponse> callback = null) {
            Send (new LeaveLobbyRequest (), callback);
        }

        /// <summary>
        /// Opens a connection to the room's server. Call <see cref="SyncVerseRoom.Join"/> on the result once
        /// <see cref="SyncVerseRoom.OnConnected"/> fires. Disconnects from the master by default.
        /// </summary>
        public SyncVerseRoom ConnectToRoom (RoomInfo room, bool disconnectFromMaster = true) {
            if (room == null) throw new ArgumentNullException (nameof (room));
            if (disconnectFromMaster) Disconnect ();
            if (string.IsNullOrEmpty (room.Ticket) && Url != null && Url.Contains ("appId=")) {
                SyncVerseLog.Warning ("Master: room has no ticket; cloud nodes will refuse it. Fetch it again with GetRoomById for a fresh ticket.");
            }
            return new SyncVerseRoom (room) { SendRttInPings = HasFeature ("pingRtt") };
        }

        // ---- lobby cache ---------------------------------------------------------

        RoomInfo Find (string id) {
            for (int i = 0; i < rooms.Count; i++) if (rooms[i].Id == id) return rooms[i];
            return null;
        }

        void HandleRoomAdded (RoomInfo room) {
            if (room == null) return;
            var existing = Find (room.Id);
            if (existing != null) {
                existing.CopyFrom (room);
                OnRoomUpdated?.Invoke (existing);
            } else {
                rooms.Add (room);
                OnRoomAdded?.Invoke (room);
            }
            OnRoomListUpdated?.Invoke (rooms);
        }

        void HandleRoomModified (RoomInfo room) {
            if (room == null) return;
            var existing = Find (room.Id);
            if (existing == null) {
                HandleRoomAdded (room);
                return;
            }
            existing.CopyFrom (room);
            OnRoomUpdated?.Invoke (existing);
            OnRoomListUpdated?.Invoke (rooms);
        }

        void HandleRoomRemoved (string roomId) {
            var existing = Find (roomId);
            if (existing == null) return;
            rooms.Remove (existing);
            OnRoomRemoved?.Invoke (existing);
            OnRoomListUpdated?.Invoke (rooms);
        }
    }
}

namespace SyncVerse {
    /// <summary>A refused connection: machine-readable code plus the server's message.</summary>
    public sealed class ConnectError {
        public readonly ConnectErrorCode Code;
        public readonly string Message;

        public ConnectError (ConnectErrorCode code, string message) {
            Code = code;
            Message = message ?? string.Empty;
        }

        /// <summary>Short human explanation per code, for logs and UI.</summary>
        public static string Describe (ConnectErrorCode code) {
            switch (code) {
                case ConnectErrorCode.InvalidAppId: return "Unknown App ID. Copy it from the SyncVerse dashboard.";
                case ConnectErrorCode.TokenRequired: return "This project requires an access token.";
                case ConnectErrorCode.InvalidToken: return "The access token is invalid or expired.";
                case ConnectErrorCode.QuotaExceeded: return "The project reached its concurrent connection (CCU) limit.";
                case ConnectErrorCode.OriginNotAllowed: return "This web origin is not in the project's allowed origins.";
                case ConnectErrorCode.ProjectPaused: return "The project is paused. Reactivate it in the dashboard.";
                case ConnectErrorCode.RateLimited: return "Too many connection attempts. Try again shortly.";
                case ConnectErrorCode.ProtocolMismatch: return "Client and server protocol versions differ. Update the SDK.";
                case ConnectErrorCode.ServiceUnavailable: return "The service is temporarily unavailable.";
                case ConnectErrorCode.InvalidTicket: return "The room ticket is missing, expired or invalid. Fetch the room again (GetRoomData) for a fresh one.";
                case ConnectErrorCode.RoomNotFound: return "The room no longer exists on that server.";
                default: return "The server refused the connection.";
            }
        }

        public override string ToString () {
            return string.IsNullOrEmpty (Message) ? $"{Code}: {Describe (Code)}" : $"{Code}: {Message}";
        }
    }
}
