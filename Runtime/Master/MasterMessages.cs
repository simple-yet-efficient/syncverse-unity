using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SyncVerse {
    /// <summary>What the master server knows about a room. Also what the lobby shows.</summary>
    public sealed class RoomInfo {
        [JsonProperty ("id")] public string Id;
        [JsonProperty ("name")] public string Name;
        [JsonProperty ("players")] public int PlayerCount;
        [JsonProperty ("maxPlayers")] public int MaxPlayers;
        /// <summary>Full WebSocket URL of the room.</summary>
        [JsonProperty ("server")] public string Server;
        [JsonProperty ("isVisible")] public bool IsVisible = true;
        [JsonProperty ("isOpen")] public bool IsOpen = true;
        [JsonProperty ("publicProps")] public Dictionary<string, string> PublicProps = new Dictionary<string, string> ();
        /// <summary>Region of the node hosting the room (cloud only).</summary>
        [JsonProperty ("region", NullValueHandling = NullValueHandling.Ignore)] public string Region;
        /// <summary>
        /// Short-lived signed ticket for connecting to <see cref="Server"/> (cloud only; ~30 s). Present only in
        /// responses addressed to this client (CreateRoom / GetRoomData / JoinRandomRoom), never in lobby events.
        /// </summary>
        [JsonProperty ("ticket", NullValueHandling = NullValueHandling.Ignore)] public string Ticket;

        [JsonIgnore] public bool IsFull => PlayerCount >= MaxPlayers;

        /// <summary>Updates this instance in place (lobby events). Keeps Ticket and Region unless the incoming ones are set.</summary>
        public void CopyFrom (RoomInfo other) {
            Name = other.Name;
            PlayerCount = other.PlayerCount;
            MaxPlayers = other.MaxPlayers;
            Server = other.Server;
            IsVisible = other.IsVisible;
            IsOpen = other.IsOpen;
            PublicProps = other.PublicProps ?? new Dictionary<string, string> ();
            if (other.Region != null) Region = other.Region;
            if (other.Ticket != null) Ticket = other.Ticket;
        }

        /// <summary>URL to open for this room: <see cref="Server"/> plus <c>?ticket=</c> when a ticket is present.</summary>
        [JsonIgnore] public string ConnectUrl => BuildConnectUrl (Server, Ticket);

        public static string BuildConnectUrl (string server, string ticket) {
            if (string.IsNullOrEmpty (ticket)) return server;
            string sep = server.Contains ("?") ? "&" : "?";
            return server + sep + "ticket=" + System.Uri.EscapeDataString (ticket);
        }

        public override string ToString () {
            return $"{Name} ({Id}) {PlayerCount}/{MaxPlayers}{(IsOpen ? "" : " closed")}{(IsVisible ? "" : " hidden")}";
        }
    }

    /// <summary>Options for <see cref="SyncVerseMaster.CreateRoom"/>.</summary>
    public sealed class RoomOptions {
        public int MaxPlayers = 32;
        public bool IsVisible = true;
        public bool IsOpen = true;
        public Dictionary<string, string> PublicProps;
    }

    /// <summary>Base of every master frame. JSON inside a binary WebSocket frame.</summary>
    public class MasterMessage {
        [JsonProperty ("type")] public MasterMessageType Type;
        [JsonProperty ("reqId", NullValueHandling = NullValueHandling.Ignore)] public int? ReqId;

        static readonly JsonSerializerSettings settings = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };

        public string ToJson () {
            return JsonConvert.SerializeObject (this, settings);
        }

        /// <summary>Parses any master frame into its concrete class, or null for unknown types.</summary>
        public static MasterMessage Parse (string json) {
            var obj = JObject.Parse (json);
            var type = (MasterMessageType) (obj.Value<int?> ("type") ?? 0);
            switch (type) {
                case MasterMessageType.Welcome: return obj.ToObject<WelcomeMessage> ();
                case MasterMessageType.CreateRoomRequest: return obj.ToObject<CreateRoomRequest> ();
                case MasterMessageType.GetRoomDataRequest: return obj.ToObject<GetRoomDataRequest> ();
                case MasterMessageType.ListRoomsRequest: return obj.ToObject<ListRoomsRequest> ();
                case MasterMessageType.JoinLobbyRequest: return obj.ToObject<JoinLobbyRequest> ();
                case MasterMessageType.LeaveLobbyRequest: return obj.ToObject<LeaveLobbyRequest> ();
                case MasterMessageType.JoinRandomRoomRequest: return obj.ToObject<JoinRandomRoomRequest> ();
                case MasterMessageType.CreateRoomResponse: return obj.ToObject<CreateRoomResponse> ();
                case MasterMessageType.GetRoomDataResponse: return obj.ToObject<GetRoomDataResponse> ();
                case MasterMessageType.ListRoomsResponse: return obj.ToObject<ListRoomsResponse> ();
                case MasterMessageType.JoinLobbyResponse: return obj.ToObject<JoinLobbyResponse> ();
                case MasterMessageType.LeaveLobbyResponse: return obj.ToObject<LeaveLobbyResponse> ();
                case MasterMessageType.JoinRandomRoomResponse: return obj.ToObject<JoinRandomRoomResponse> ();
                case MasterMessageType.RoomCreatedEvent: return obj.ToObject<RoomCreatedEvent> ();
                case MasterMessageType.RoomDestroyedEvent: return obj.ToObject<RoomDestroyedEvent> ();
                case MasterMessageType.RoomModifiedEvent: return obj.ToObject<RoomModifiedEvent> ();
                case MasterMessageType.Unknown: return obj.ToObject<UnknownMasterMessage> ();
            }
            return null;
        }
    }

    public sealed class UnknownMasterMessage : MasterMessage { }

    public sealed class WelcomeMessage : MasterMessage {
        [JsonProperty ("protocol")] public int Protocol;
        [JsonProperty ("serverVersion")] public string ServerVersion;
        /// <summary>Additive features (server 0.3.0+), e.g. "kickPlayer". Null on older servers.</summary>
        [JsonProperty ("features", NullValueHandling = NullValueHandling.Ignore)] public string[] Features;
        /// <summary>Server region (cloud only).</summary>
        [JsonProperty ("region", NullValueHandling = NullValueHandling.Ignore)] public string Region;
    }

    // ---- requests ----------------------------------------------------------------

    public sealed class CreateRoomRequest : MasterMessage {
        [JsonProperty ("roomName")] public string RoomName;
        [JsonProperty ("maxPlayers")] public int MaxPlayers;
        [JsonProperty ("isVisible")] public bool IsVisible;
        [JsonProperty ("isOpen")] public bool IsOpen;
        [JsonProperty ("publicProps", NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, string> PublicProps;
        public CreateRoomRequest () { Type = MasterMessageType.CreateRoomRequest; }
    }

    public sealed class GetRoomDataRequest : MasterMessage {
        [JsonProperty ("roomId", NullValueHandling = NullValueHandling.Ignore)] public string RoomId;
        [JsonProperty ("roomName", NullValueHandling = NullValueHandling.Ignore)] public string RoomName;
        public GetRoomDataRequest () { Type = MasterMessageType.GetRoomDataRequest; }
    }

    public sealed class ListRoomsRequest : MasterMessage {
        public ListRoomsRequest () { Type = MasterMessageType.ListRoomsRequest; }
    }

    public sealed class JoinLobbyRequest : MasterMessage {
        public JoinLobbyRequest () { Type = MasterMessageType.JoinLobbyRequest; }
    }

    public sealed class LeaveLobbyRequest : MasterMessage {
        public LeaveLobbyRequest () { Type = MasterMessageType.LeaveLobbyRequest; }
    }

    public sealed class JoinRandomRoomRequest : MasterMessage {
        public JoinRandomRoomRequest () { Type = MasterMessageType.JoinRandomRoomRequest; }
    }

    // ---- responses ---------------------------------------------------------------

    public sealed class CreateRoomResponse : MasterMessage {
        [JsonProperty ("status")] public CreateRoomResponseStatus Status;
        [JsonProperty ("room")] public RoomInfo Room;
        [JsonIgnore] public bool Success => Status == CreateRoomResponseStatus.Success;
    }

    public sealed class GetRoomDataResponse : MasterMessage {
        [JsonProperty ("status")] public GetRoomDataResponseStatus Status;
        [JsonProperty ("room")] public RoomInfo Room;
        [JsonIgnore] public bool Success => Status == GetRoomDataResponseStatus.Success;
    }

    public sealed class ListRoomsResponse : MasterMessage {
        [JsonProperty ("rooms")] public List<RoomInfo> Rooms = new List<RoomInfo> ();
    }

    public sealed class JoinLobbyResponse : MasterMessage {
        [JsonProperty ("status")] public JoinLobbyResponseStatus Status;
        [JsonIgnore] public bool Success => Status == JoinLobbyResponseStatus.Success;
    }

    public sealed class LeaveLobbyResponse : MasterMessage {
        [JsonProperty ("status")] public LeaveLobbyResponseStatus Status;
        [JsonIgnore] public bool Success => Status == LeaveLobbyResponseStatus.Success;
    }

    public sealed class JoinRandomRoomResponse : MasterMessage {
        [JsonProperty ("status")] public JoinRandomRoomResponseStatus Status;
        [JsonProperty ("room")] public RoomInfo Room;
        [JsonIgnore] public bool Success => Status == JoinRandomRoomResponseStatus.Success;
    }

    // ---- lobby events ------------------------------------------------------------

    public sealed class RoomCreatedEvent : MasterMessage {
        [JsonProperty ("room")] public RoomInfo Room;
    }

    public sealed class RoomModifiedEvent : MasterMessage {
        [JsonProperty ("room")] public RoomInfo Room;
    }

    public sealed class RoomDestroyedEvent : MasterMessage {
        [JsonProperty ("roomId")] public string RoomId;
    }
}
