namespace SyncVerse {
    /// <summary>Rooms-channel message ids. Values are the wire contract; mirror of the server's RoomMessageType.ts.</summary>
    public enum RoomMessageType : ushort {
        Unknown = 0,

        // client → server
        JoinAsPlayerRequest = 0x01,
        UpdateMyProps = 0x02,
        LeaveRequest = 0x03,
        SetRoomPublicProps = 0x04,
        SetRoomProps = 0x05,
        TransferOwnership = 0x06,
        RequestOwnership = 0x07,
        SetRoomOptions = 0x08,
        /// <summary>Round-trip probe; allowed before joining.</summary>
        PingRequest = 0x09,
        /// <summary>Asks the room node for a short-lived signed voice grant (Voice Pro). Joined players only. Servers without it answer ErrorEvent(InvalidMessage).</summary>
        VoiceGrantRequest = 0x0a,
        /// <summary>Master client removes a player (server 0.3.0+, Welcome feature "kickPlayer"). Older servers answer ErrorEvent(InvalidMessage).</summary>
        KickPlayer = 0x0b,
        /// <summary>Master client hands the master role to another player (server 0.3.0+, feature "setMasterClient").</summary>
        SetMasterClient = 0x0c,
        /// <summary>Asks for a datagram side channel for Unreliable state (CONTRACT §2.13, pilot). Joined players only. Older servers answer ErrorEvent(InvalidMessage).</summary>
        DatagramBindRequest = 0x0d,
        /// <summary>First frame of a <c>?resume=1</c> socket: reclaim a held seat (server 0.6.0, feature "resume", CONTRACT §2.14).</summary>
        ResumeRequest = 0x0e,
        /// <summary>Master client creates, re-arms or removes a server-held token (feature "token", CONTRACT §2.15).</summary>
        TokenSet = 0x0f,
        /// <summary>The token holder passes it on; the server judges it (feature "token").</summary>
        TokenPass = 0x10,

        // server → client responses
        JoinAsPlayerResponse = 0x11,
        PongResponse = 0x12,
        VoiceGrantResponse = 0x13,
        DatagramBindResponse = 0x14,
        /// <summary>Answer to <see cref="ResumeRequest"/> (server 0.6.0).</summary>
        ResumeResponse = 0x15,

        // server → client events
        PlayerJoinedEvent = 0x21,
        PlayerPropsUpdatedEvent = 0x22,
        PlayerLeftEvent = 0x23,
        RoomPublicPropsUpdatedEvent = 0x24,
        RoomPropsUpdatedEvent = 0x25,
        MasterClientChangedEvent = 0x26,
        OwnershipChangedEvent = 0x27,
        RoomOptionsChangedEvent = 0x28,
        OwnershipRequestedEvent = 0x29,
        ErrorEvent = 0x2a,
        /// <summary>To the kicked player only, right before the server closes the socket (4009).</summary>
        KickedEvent = 0x2b,
        /// <summary>A player's socket dropped and its seat is held, or it came back (server 0.6.0, feature "resume").</summary>
        PlayerConnectionEvent = 0x2c,
        /// <summary>Server-held token state change or rejection (server 0.6.0, feature "token").</summary>
        TokenEvent = 0x2d,
        /// <summary>Server-measured RTT per player (server 0.6.0, feature "rtt"; only after joining with <see cref="JoinFlags.Rtt"/>).</summary>
        PlayerRttEvent = 0x2e,

        // view messages (relayed): header + u32 viewId, payload from offset 8
        Instantiate = 0x31,
        Destroy = 0x32,
        Unreliable = 0x33,
        Reliable = 0x34,
        ReliableRPC = 0x35,
        BufferedRPC = 0x36,
        LastBufferedRPC = 0x37,
    }

    public enum JoinAsPlayerResponseStatus : ushort {
        Success = 0,
        UnknownError = 1,
        RoomFull = 2,
        RoomClosed = 3,
        AlreadyJoined = 4,
        /// <summary>The room's master client kicked this client and the rejoin block (server KICK_BAN_MS) has not run out.</summary>
        Kicked = 5,
    }

    /// <summary>Trailing byte of <see cref="JoinAsPlayerRequest"/> (server 0.6.0). Send only to servers that advertise the matching feature.</summary>
    [System.Flags]
    public enum JoinFlags : byte {
        None = 0,
        /// <summary>Hold my seat if my socket drops and give me a resume credential (feature "resume").</summary>
        Resume = 1,
        /// <summary>Send me <see cref="PlayerRttEvent"/> (feature "rtt").</summary>
        Rtt = 2,
    }

    public enum ResumeStatus : byte {
        Ok = 0,
        /// <summary>No held seat with that id (or the window ended). Join again.</summary>
        NotFound = 1,
        /// <summary>Wrong, used or oversized credential.</summary>
        Denied = 2,
        /// <summary>The server has resume turned off.</summary>
        Unavailable = 3,
    }

    public enum PlayerConnectionState : byte {
        /// <summary>The socket dropped; the seat is held for the resume window.</summary>
        Suspended = 0,
        /// <summary>The player resumed on a new socket.</summary>
        Resumed = 1,
    }

    public enum TokenEventKind : byte {
        /// <summary>Snapshot of one token (late join / resume).</summary>
        State = 0,
        Set = 1,
        Pass = 2,
        /// <summary>Your TokenSet / TokenPass was refused; sent to you only. See <see cref="TokenRejectReason"/>.</summary>
        Rejected = 3,
        /// <summary>The deadline passed; FromId is who held it. Fires once per arm.</summary>
        Expired = 4,
        /// <summary>The holder left for good; FromId is who it was. The token is now unheld and disarmed.</summary>
        HolderGone = 5,
        Removed = 6,
    }

    public enum TokenRejectReason : byte {
        None = 0,
        UnknownToken = 1,
        NotArmed = 2,
        Expired = 3,
        NotHolder = 4,
        WrongKey = 5,
        UnknownTarget = 6,
        NotMaster = 7,
        TooManyTokens = 8,
        BadRequest = 9,
    }

    public enum VoiceGrantStatus : byte {
        /// <summary>The response carries a signed grant.</summary>
        Ok = 0,
        /// <summary>This server issues no voice grants (self-hosted, or voice not configured on the node).</summary>
        Unavailable = 1,
    }

    public enum DatagramBindStatus : byte {
        /// <summary>The response carries a one-time token and the <see cref="DatagramTransport"/> bits it works on.</summary>
        Ok = 0,
        /// <summary>No datagram transport, or the bind was refused (rate limit, node busy). Stay on the WebSocket.</summary>
        Unavailable = 1,
    }

    /// <summary>Bits of <see cref="DatagramBindResponse.Transports"/>: which side channels accept the bind token. Clients try only those.</summary>
    [System.Flags]
    public enum DatagramTransport : byte {
        None = 0,
        /// <summary>HTTP/3 WebTransport session at <see cref="DatagramBindResponse.Url"/> (already carries <c>?bind=&lt;token&gt;</c>).</summary>
        WebTransport = 1,
        /// <summary>WebRTC data channel signalled with <c>POST &lt;room origin&gt;/rtc?bind=&lt;token&gt;</c>.</summary>
        WebRtc = 2,
    }

    /// <summary>Who may take a view. Scene views are always owned by the master client and behave as Fixed.</summary>
    public enum OwnershipMode : byte {
        /// <summary>Only the current owner (or the master client) may transfer.</summary>
        Fixed = 0,
        /// <summary>Any player may take ownership without asking.</summary>
        Takeover = 1,
        /// <summary>A player asks; the owner decides via <see cref="SyncVerseRoom.OnOwnershipRequested"/>.</summary>
        Request = 2,
    }

    /// <summary>Wire-level RPC routing. The public <see cref="RpcTarget"/> enum maps onto this plus a message type.</summary>
    public enum RpcWireTarget : byte {
        Others = 0,
        All = 1,
        MasterClient = 2,
        Player = 3,
    }

    public enum RoomErrorCode : ushort {
        Unknown = 0,
        NotJoined = 1,
        NotMasterClient = 2,
        NotOwner = 3,
        InvalidMessage = 4,
        BufferLimit = 5,
        UnknownView = 6,
        OwnershipDenied = 7,
        InvalidTarget = 8,
        UnknownPlayer = 9,
        // 10, 11: reserved (connection refusals are HTTP errors before the upgrade, see ConnectErrorCode).
        /// <summary>Too many frames per second; the frame was dropped.</summary>
        RateLimited = 12,
        /// <summary>Removed by the operator. The server closes (4002).</summary>
        Kicked = 13,
    }

    /// <summary>View ids are u32: high 16 bits = creator player id (0 for scene views), low 16 bits = per-creator index.</summary>
    public static class ViewIds {
        public const ushort SceneCreator = 0;

        public static uint Make (ushort creatorId, ushort index) {
            return ((uint) creatorId << 16) | index;
        }

        public static ushort Creator (uint viewId) {
            return (ushort) (viewId >> 16);
        }

        public static ushort Index (uint viewId) {
            return (ushort) (viewId & 0xffff);
        }

        public static bool IsScene (uint viewId) {
            return Creator (viewId) == SceneCreator;
        }

        public static bool IsViewMessage (RoomMessageType type) {
            return type >= RoomMessageType.Instantiate && type <= RoomMessageType.LastBufferedRPC;
        }

        public static bool IsRpcMessage (RoomMessageType type) {
            return type >= RoomMessageType.ReliableRPC && type <= RoomMessageType.LastBufferedRPC;
        }
    }
}
