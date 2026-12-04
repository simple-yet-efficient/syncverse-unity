namespace SyncVerse {
    /// <summary>Master-channel (JSON) message ids. Mirror of the server's MasterMessageType.ts.</summary>
    public enum MasterMessageType : ushort {
        Unknown = 0,

        CreateRoomRequest = 0x01,
        GetRoomDataRequest = 0x02,
        ListRoomsRequest = 0x03,
        JoinLobbyRequest = 0x04,
        LeaveLobbyRequest = 0x05,
        JoinRandomRoomRequest = 0x06,

        CreateRoomResponse = 0x11,
        GetRoomDataResponse = 0x12,
        ListRoomsResponse = 0x13,
        JoinLobbyResponse = 0x14,
        LeaveLobbyResponse = 0x15,
        JoinRandomRoomResponse = 0x16,

        RoomCreatedEvent = 0x21,
        RoomDestroyedEvent = 0x22,
        RoomModifiedEvent = 0x23,

        /// <summary>Sent once right after the socket opens.</summary>
        Welcome = 0x30,
    }

    public enum CreateRoomResponseStatus {
        Success = 0,
        UnknownError = 1,
        DuplicatedNameError = 2,
        NoRoomsServer = 3,
        ServerFull = 4,
        InvalidName = 5,
        /// <summary>The project already has its plan's maximum of concurrent rooms (cloud).</summary>
        RoomLimit = 6,
        /// <summary>The access token is restricted to another room.</summary>
        NotAllowed = 7,
    }

    public enum GetRoomDataResponseStatus {
        Success = 0,
        NotFound = 1,
        NotAllowed = 2,
    }

    public enum JoinLobbyResponseStatus {
        Success = 0,
        UnknownError = 1,
        AlreadyJoinedError = 2,
    }

    public enum LeaveLobbyResponseStatus {
        Success = 0,
        UnknownError = 1,
        NotJoinedError = 2,
    }

    public enum JoinRandomRoomResponseStatus {
        Success = 0,
        NoRoomAvailable = 1,
        NotAllowed = 2,
    }

    /// <summary>
    /// Why a server refused a connection. Refusals are HTTP errors before the WebSocket upgrade; the SDK reads the
    /// reason from the server's <c>/check</c> endpoint (<see cref="ConnectDiagnostics"/>).
    /// </summary>
    public enum ConnectErrorCode {
        Unknown = 0,
        InvalidAppId = 1,
        TokenRequired = 2,
        InvalidToken = 3,
        QuotaExceeded = 4,
        OriginNotAllowed = 5,
        ProjectPaused = 6,
        RateLimited = 7,
        ProtocolMismatch = 8,
        ServiceUnavailable = 9,
        /// <summary>Rooms: missing, expired or forged ticket (or a ticket for another room / node).</summary>
        InvalidTicket = 10,
        /// <summary>Rooms: the room does not exist on that server.</summary>
        RoomNotFound = 11,
    }
}
