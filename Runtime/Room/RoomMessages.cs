using System;
using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// Rooms-channel frames. Every frame starts with u16 type, u16 ownerId. View messages add a u32 viewId.
    /// Encoders write into a shared stream and return a segment that is only valid until the next encode
    /// (the transport copies on Send). Decoders read from the received segment without copying.
    /// </summary>
    public class RoomMessage {
        public const int HeaderSize = 4;
        public const int ViewHeaderSize = 8;

        public readonly RoomMessageType Type;
        /// <summary>Player id of the sender / subject. 0 before joining.</summary>
        public readonly ushort OwnerId;

        public RoomMessage (RoomMessageType type, ushort ownerId) {
            Type = type;
            OwnerId = ownerId;
        }

        // ---- shared writer -------------------------------------------------------

        static readonly SyncVerseStream writer = new SyncVerseStream (512);

        internal static SyncVerseStream BeginWrite (RoomMessageType type, ushort ownerId) {
            writer.Reset ();
            writer.Write ((ushort) type);
            writer.Write (ownerId);
            return writer;
        }

        internal static SyncVerseStream BeginWrite (RoomMessageType type, ushort ownerId, uint viewId) {
            var s = BeginWrite (type, ownerId);
            s.Write (viewId);
            return s;
        }

        // ---- decoding ------------------------------------------------------------

        /// <summary>Decodes any rooms frame. Throws on malformed input.</summary>
        public static RoomMessage Decode (ArraySegment<byte> frame) {
            var s = new SyncVerseStream (frame);
            var type = (RoomMessageType) s.ReadUInt16 ();
            ushort ownerId = s.ReadUInt16 ();
            switch (type) {
                case RoomMessageType.JoinAsPlayerRequest: {
                    string name = s.ReadString ();
                    var props = StringDictionary.Read (s);
                    return new JoinAsPlayerRequest (name, props, s.Remaining >= 1 ? (JoinFlags) s.ReadByte () : JoinFlags.None);
                }
                case RoomMessageType.UpdateMyProps:
                case RoomMessageType.SetRoomProps:
                case RoomMessageType.SetRoomPublicProps: return new PropsRequest (type, ownerId, StringDictionary.Read (s));
                case RoomMessageType.LeaveRequest: return new LeaveRequest (ownerId);
                case RoomMessageType.TransferOwnership: return new TransferOwnershipRequest (ownerId, s.ReadUInt32 (), s.ReadUInt16 ());
                case RoomMessageType.RequestOwnership: return new RequestOwnershipRequest (ownerId, s.ReadUInt32 ());
                case RoomMessageType.SetRoomOptions: return new SetRoomOptionsRequest (ownerId, s.ReadBool (), s.ReadBool ());
                case RoomMessageType.PingRequest: {
                    uint clientTime = s.ReadUInt32 ();
                    return new PingRequest (ownerId, clientTime, s.Remaining >= 2 ? s.ReadUInt16 () : -1);
                }
                case RoomMessageType.PongResponse: return new PongResponse (ownerId, s.ReadUInt32 (), s.ReadUInt32 ());
                case RoomMessageType.VoiceGrantRequest: return new VoiceGrantRequest (ownerId, s.ReadUInt32 ());
                case RoomMessageType.VoiceGrantResponse: return new VoiceGrantResponse (ownerId, s.ReadUInt32 (), (VoiceGrantStatus) s.ReadByte (), s.ReadString ());
                case RoomMessageType.KickPlayer: return new KickPlayerRequest (ownerId, s.ReadUInt16 (), s.ReadByte ());
                case RoomMessageType.SetMasterClient: return new SetMasterClientRequest (ownerId, s.ReadUInt16 ());
                case RoomMessageType.DatagramBindRequest: return new DatagramBindRequest (ownerId, s.ReadUInt32 ());
                case RoomMessageType.DatagramBindResponse:
                    return new DatagramBindResponse (ownerId, s.ReadUInt32 (), (DatagramBindStatus) s.ReadByte (), s.ReadString (), s.ReadString (), s.ReadUInt16 (), s.ReadString (), (DatagramTransport) s.ReadByte ());

                case RoomMessageType.JoinAsPlayerResponse: {
                    var r = new JoinAsPlayerResponse (ownerId, (JoinAsPlayerResponseStatus) s.ReadUInt16 (), s.ReadUInt16 (), s.ReadBool (), s.ReadBool (), StringDictionary.Read (s), StringDictionary.Read (s));
                    if (s.Remaining >= 1) r.Extra = JoinExtra.Read (s);
                    return r;
                }
                case RoomMessageType.ResumeRequest: return new ResumeRequest (ownerId, s.ReadString ());
                case RoomMessageType.ResumeResponse:
                    return new ResumeResponse (ownerId, (ResumeStatus) s.ReadByte (), s.ReadUInt16 (), s.ReadBool (), s.ReadBool (), StringDictionary.Read (s), StringDictionary.Read (s), s.ReadString (), s.ReadUInt16 ());
                case RoomMessageType.TokenSet:
                    return new TokenSetRequest (ownerId, s.ReadUInt16 (), s.ReadUInt16 (), s.ReadString (), s.ReadUInt32 (), s.ReadUInt16 (), s.ReadUInt16 ());
                case RoomMessageType.TokenPass: return new TokenPassRequest (ownerId, s.ReadUInt16 (), s.ReadString (), s.ReadUInt16 (), s.ReadString ());
                case RoomMessageType.PlayerConnectionEvent: return new PlayerConnectionEvent (ownerId, (PlayerConnectionState) s.ReadByte ());
                case RoomMessageType.TokenEvent:
                    return new TokenEvent (ownerId, (TokenEventKind) s.ReadByte (), (TokenRejectReason) s.ReadByte (), s.ReadUInt16 (), s.ReadUInt16 (), s.ReadString (), s.ReadUInt16 (), s.ReadString (), s.ReadUInt32 (), s.ReadUInt32 ());
                case RoomMessageType.PlayerRttEvent: {
                    int n = s.ReadByte ();
                    var list = new PlayerRtt[n];
                    for (int i = 0; i < n; i++) list[i] = new PlayerRtt (s.ReadUInt16 (), s.ReadUInt16 ());
                    return new PlayerRttEvent (list);
                }
                case RoomMessageType.PlayerJoinedEvent: return new PlayerJoinedEvent (ownerId, s.ReadString (), StringDictionary.Read (s));
                case RoomMessageType.PlayerPropsUpdatedEvent:
                case RoomMessageType.RoomPropsUpdatedEvent:
                case RoomMessageType.RoomPublicPropsUpdatedEvent: return new PropsUpdatedEvent (type, ownerId, StringDictionary.Read (s));
                case RoomMessageType.PlayerLeftEvent: return new PlayerLeftEvent (ownerId);
                case RoomMessageType.MasterClientChangedEvent: return new MasterClientChangedEvent (ownerId);
                case RoomMessageType.OwnershipChangedEvent: return new OwnershipChangedEvent (ownerId, s.ReadUInt32 (), s.ReadUInt16 ());
                case RoomMessageType.RoomOptionsChangedEvent: return new RoomOptionsChangedEvent (ownerId, s.ReadBool (), s.ReadBool ());
                case RoomMessageType.OwnershipRequestedEvent: return new OwnershipRequestedEvent (ownerId, s.ReadUInt32 ());
                case RoomMessageType.ErrorEvent: return new ErrorEvent ((RoomErrorCode) s.ReadUInt16 (), s.ReadString ());
                case RoomMessageType.KickedEvent: return new KickedEvent (ownerId, s.ReadByte (), s.ReadUInt32 ());
            }
            if (ViewIds.IsViewMessage (type)) {
                uint viewId = s.ReadUInt32 ();
                if (type == RoomMessageType.Instantiate) {
                    var mode = (OwnershipMode) s.ReadByte ();
                    string prefab = s.ReadString ();
                    var position = s.ReadVector3 ();
                    var rotation = s.ReadQuaternion ();
                    var data = s.ReadBytesSegment ();
                    return new InstantiateMessage (ownerId, viewId, mode, prefab, position, rotation, data);
                }
                if (ViewIds.IsRpcMessage (type)) {
                    var targets = (RpcWireTarget) s.ReadByte ();
                    ushort targetPlayer = targets == RpcWireTarget.Player ? s.ReadUInt16 () : (ushort) 0;
                    string method = s.ReadString ();
                    return new RpcMessage (type, ownerId, viewId, targets, targetPlayer, method, s.ReadRest ());
                }
                return new ViewMessage (type, ownerId, viewId, s.ReadRest ());
            }
            return new UnknownRoomMessage (type, ownerId, s.ReadRest ());
        }
    }

    // ---- client → server ---------------------------------------------------------

    public sealed class JoinAsPlayerRequest : RoomMessage {
        public readonly string Name;
        public readonly StringDictionary Props;
        /// <summary>Trailing flags (server 0.6.0). None = the byte was absent.</summary>
        public readonly JoinFlags Flags;
        public JoinAsPlayerRequest (string name, StringDictionary props, JoinFlags flags = JoinFlags.None) : base (RoomMessageType.JoinAsPlayerRequest, 0) { Name = name; Props = props; Flags = flags; }

        public static ArraySegment<byte> Encode (string name, StringDictionary props) {
            return Encode (name, props, JoinFlags.None);
        }

        /// <param name="flags">None: the byte is not written (the pre-0.6.0 frame).</param>
        public static ArraySegment<byte> Encode (string name, StringDictionary props, JoinFlags flags) {
            var s = BeginWrite (RoomMessageType.JoinAsPlayerRequest, 0);
            s.Write (name ?? string.Empty);
            StringDictionary.Write (s, props);
            if (flags != JoinFlags.None) s.Write ((byte) flags);
            return s.ToArraySegment ();
        }
    }

    /// <summary>UpdateMyProps / SetRoomProps / SetRoomPublicProps. Props are a delta; empty value deletes.</summary>
    public sealed class PropsRequest : RoomMessage {
        public readonly StringDictionary Props;
        public PropsRequest (RoomMessageType type, ushort ownerId, StringDictionary props) : base (type, ownerId) { Props = props; }

        public static ArraySegment<byte> Encode (RoomMessageType type, ushort ownerId, StringDictionary props) {
            var s = BeginWrite (type, ownerId);
            StringDictionary.Write (s, props);
            return s.ToArraySegment ();
        }
    }

    public sealed class LeaveRequest : RoomMessage {
        public LeaveRequest (ushort ownerId) : base (RoomMessageType.LeaveRequest, ownerId) { }
        public static ArraySegment<byte> Encode (ushort ownerId) { return BeginWrite (RoomMessageType.LeaveRequest, ownerId).ToArraySegment (); }
    }

    public sealed class TransferOwnershipRequest : RoomMessage {
        public readonly uint ViewId;
        public readonly ushort NewOwnerId;
        public TransferOwnershipRequest (ushort ownerId, uint viewId, ushort newOwnerId) : base (RoomMessageType.TransferOwnership, ownerId) { ViewId = viewId; NewOwnerId = newOwnerId; }

        public static ArraySegment<byte> Encode (ushort ownerId, uint viewId, ushort newOwnerId) {
            var s = BeginWrite (RoomMessageType.TransferOwnership, ownerId);
            s.Write (viewId);
            s.Write (newOwnerId);
            return s.ToArraySegment ();
        }
    }

    public sealed class RequestOwnershipRequest : RoomMessage {
        public readonly uint ViewId;
        public RequestOwnershipRequest (ushort ownerId, uint viewId) : base (RoomMessageType.RequestOwnership, ownerId) { ViewId = viewId; }

        public static ArraySegment<byte> Encode (ushort ownerId, uint viewId) {
            var s = BeginWrite (RoomMessageType.RequestOwnership, ownerId);
            s.Write (viewId);
            return s.ToArraySegment ();
        }
    }

    public sealed class SetRoomOptionsRequest : RoomMessage {
        public readonly bool IsOpen;
        public readonly bool IsVisible;
        public SetRoomOptionsRequest (ushort ownerId, bool isOpen, bool isVisible) : base (RoomMessageType.SetRoomOptions, ownerId) { IsOpen = isOpen; IsVisible = isVisible; }

        public static ArraySegment<byte> Encode (ushort ownerId, bool isOpen, bool isVisible) {
            var s = BeginWrite (RoomMessageType.SetRoomOptions, ownerId);
            s.Write (isOpen);
            s.Write (isVisible);
            return s.ToArraySegment ();
        }
    }

    /// <summary>
    /// Round-trip probe. ClientTime is opaque to the server and echoed in the pong. With server feature "pingRtt"
    /// (0.4.0) the client may append its last round trip as a trailing u16 (<see cref="LastRttMs"/>, -1 = absent).
    /// </summary>
    public sealed class PingRequest : RoomMessage {
        public readonly uint ClientTime;
        public readonly int LastRttMs;
        public PingRequest (ushort ownerId, uint clientTime, int lastRttMs = -1) : base (RoomMessageType.PingRequest, ownerId) {
            ClientTime = clientTime;
            LastRttMs = lastRttMs;
        }

        /// <param name="lastRttMs">Below 0: not sent (the frame is the pre-0.4.0 one). Clamped to 65535.</param>
        public static ArraySegment<byte> Encode (ushort ownerId, uint clientTime, int lastRttMs = -1) {
            var s = BeginWrite (RoomMessageType.PingRequest, ownerId);
            s.Write (clientTime);
            if (lastRttMs >= 0) s.Write ((ushort) Math.Min (lastRttMs, 65535));
            return s.ToArraySegment ();
        }
    }

    public sealed class PongResponse : RoomMessage {
        public readonly uint ClientTime;
        /// <summary>Server wall clock, ms since epoch modulo 2^32.</summary>
        public readonly uint ServerTime;
        public PongResponse (ushort ownerId, uint clientTime, uint serverTime) : base (RoomMessageType.PongResponse, ownerId) { ClientTime = clientTime; ServerTime = serverTime; }

        public static ArraySegment<byte> Encode (ushort ownerId, uint clientTime, uint serverTime) {
            var s = BeginWrite (RoomMessageType.PongResponse, ownerId);
            s.Write (clientTime);
            s.Write (serverTime);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Asks for a voice grant (Voice Pro). RequestId is opaque to the server and echoed in the response.</summary>
    public sealed class VoiceGrantRequest : RoomMessage {
        public readonly uint RequestId;
        public VoiceGrantRequest (ushort ownerId, uint requestId) : base (RoomMessageType.VoiceGrantRequest, ownerId) { RequestId = requestId; }

        public static ArraySegment<byte> Encode (ushort ownerId, uint requestId) {
            var s = BeginWrite (RoomMessageType.VoiceGrantRequest, ownerId);
            s.Write (requestId);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Answer to <see cref="VoiceGrantRequest"/>, sent only to the asking socket.</summary>
    public sealed class VoiceGrantResponse : RoomMessage {
        public readonly uint RequestId;
        public readonly VoiceGrantStatus Status;
        /// <summary>Signed grant, opaque to clients (pass it to the voice token endpoint). Empty unless Status is Ok.</summary>
        public readonly string Grant;
        public VoiceGrantResponse (ushort ownerId, uint requestId, VoiceGrantStatus status, string grant) : base (RoomMessageType.VoiceGrantResponse, ownerId) {
            RequestId = requestId;
            Status = status;
            Grant = grant;
        }

        public static ArraySegment<byte> Encode (ushort ownerId, uint requestId, VoiceGrantStatus status, string grant) {
            var s = BeginWrite (RoomMessageType.VoiceGrantResponse, ownerId);
            s.Write (requestId);
            s.Write ((byte) status);
            s.Write (grant ?? string.Empty);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Asks for a datagram side channel (CONTRACT §2.13). <c>requestId</c> is echoed in <see cref="DatagramBindResponse"/>.</summary>
    public sealed class DatagramBindRequest : RoomMessage {
        public readonly uint RequestId;
        public DatagramBindRequest (ushort ownerId, uint requestId) : base (RoomMessageType.DatagramBindRequest, ownerId) { RequestId = requestId; }

        public static ArraySegment<byte> Encode (ushort ownerId, uint requestId) {
            var s = BeginWrite (RoomMessageType.DatagramBindRequest, ownerId);
            s.Write (requestId);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Answer to <see cref="DatagramBindRequest"/>, sent only to the asking socket. Strings "", size 0 and transports 0 unless Ok.</summary>
    public sealed class DatagramBindResponse : RoomMessage {
        public readonly uint RequestId;
        public readonly DatagramBindStatus Status;
        /// <summary>WebTransport session URL, already carrying <c>?bind=&lt;token&gt;</c> ("" without WebTransport).</summary>
        public readonly string Url;
        /// <summary>One-time bind token (~10 s, single use, bound to this socket).</summary>
        public readonly string Token;
        /// <summary>Largest frame that may travel as one datagram; bigger frames stay on the WebSocket.</summary>
        public readonly ushort MaxDatagramSize;
        /// <summary>Base64 SHA-256 of the WebTransport certificate DER for <c>serverCertificateHashes</c>; "" = CA-trusted.</summary>
        public readonly string CertHash;
        /// <summary>Side channels the token works on.</summary>
        public readonly DatagramTransport Transports;

        public DatagramBindResponse (ushort ownerId, uint requestId, DatagramBindStatus status, string url, string token, ushort maxDatagramSize, string certHash, DatagramTransport transports)
            : base (RoomMessageType.DatagramBindResponse, ownerId) {
            RequestId = requestId; Status = status; Url = url; Token = token; MaxDatagramSize = maxDatagramSize; CertHash = certHash; Transports = transports;
        }

        public static ArraySegment<byte> Encode (ushort ownerId, uint requestId, DatagramBindStatus status, string url, string token, ushort maxDatagramSize, string certHash, DatagramTransport transports) {
            var s = BeginWrite (RoomMessageType.DatagramBindResponse, ownerId);
            s.Write (requestId);
            s.Write ((byte) status);
            s.Write (url ?? string.Empty);
            s.Write (token ?? string.Empty);
            s.Write (maxDatagramSize);
            s.Write (certHash ?? string.Empty);
            s.Write ((byte) transports);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Master client only: remove a player. Reason is opaque to the server (0 = none) and reaches the target in <see cref="KickedEvent"/>.</summary>
    public sealed class KickPlayerRequest : RoomMessage {
        public readonly ushort TargetPlayerId;
        public readonly byte Reason;
        public KickPlayerRequest (ushort ownerId, ushort targetPlayerId, byte reason) : base (RoomMessageType.KickPlayer, ownerId) { TargetPlayerId = targetPlayerId; Reason = reason; }

        public static ArraySegment<byte> Encode (ushort ownerId, ushort targetPlayerId, byte reason) {
            var s = BeginWrite (RoomMessageType.KickPlayer, ownerId);
            s.Write (targetPlayerId);
            s.Write (reason);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Master client only: make another player the master client.</summary>
    public sealed class SetMasterClientRequest : RoomMessage {
        public readonly ushort NewMasterId;
        public SetMasterClientRequest (ushort ownerId, ushort newMasterId) : base (RoomMessageType.SetMasterClient, ownerId) { NewMasterId = newMasterId; }

        public static ArraySegment<byte> Encode (ushort ownerId, ushort newMasterId) {
            var s = BeginWrite (RoomMessageType.SetMasterClient, ownerId);
            s.Write (newMasterId);
            return s.ToArraySegment ();
        }
    }

    /// <summary>First frame on a <c>?resume=1</c> socket (CONTRACT §2.14). OwnerId = the held player's id.</summary>
    public sealed class ResumeRequest : RoomMessage {
        public readonly string Credential;
        public ResumeRequest (ushort ownerId, string credential) : base (RoomMessageType.ResumeRequest, ownerId) { Credential = credential; }

        public static ArraySegment<byte> Encode (ushort ownerId, string credential) {
            var s = BeginWrite (RoomMessageType.ResumeRequest, ownerId);
            s.Write (credential ?? string.Empty);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Master client only. HolderId 0 removes the token, <see cref="TokenEvent.HolderMaster"/> = whoever is master. Deadline 0 = disarmed.</summary>
    public sealed class TokenSetRequest : RoomMessage {
        public readonly ushort TokenId;
        public readonly ushort HolderId;
        public readonly string HolderKey;
        public readonly uint Deadline;
        public readonly ushort CatchGraceMs;
        public readonly ushort MaxExtendMs;
        public TokenSetRequest (ushort ownerId, ushort tokenId, ushort holderId, string holderKey, uint deadline, ushort catchGraceMs, ushort maxExtendMs) : base (RoomMessageType.TokenSet, ownerId) {
            TokenId = tokenId; HolderId = holderId; HolderKey = holderKey; Deadline = deadline; CatchGraceMs = catchGraceMs; MaxExtendMs = maxExtendMs;
        }

        public static ArraySegment<byte> Encode (ushort ownerId, ushort tokenId, ushort holderId, string holderKey, uint deadline, ushort catchGraceMs, ushort maxExtendMs) {
            var s = BeginWrite (RoomMessageType.TokenSet, ownerId);
            s.Write (tokenId);
            s.Write (holderId);
            s.Write (holderKey ?? string.Empty);
            s.Write (deadline);
            s.Write (catchGraceMs);
            s.Write (maxExtendMs);
            return s.ToArraySegment ();
        }
    }

    public sealed class TokenPassRequest : RoomMessage {
        public readonly ushort TokenId;
        public readonly string FromKey;
        public readonly ushort ToPlayerId;
        public readonly string ToKey;
        public TokenPassRequest (ushort ownerId, ushort tokenId, string fromKey, ushort toPlayerId, string toKey) : base (RoomMessageType.TokenPass, ownerId) {
            TokenId = tokenId; FromKey = fromKey; ToPlayerId = toPlayerId; ToKey = toKey;
        }

        public static ArraySegment<byte> Encode (ushort ownerId, ushort tokenId, string fromKey, ushort toPlayerId, string toKey) {
            var s = BeginWrite (RoomMessageType.TokenPass, ownerId);
            s.Write (tokenId);
            s.Write (fromKey ?? string.Empty);
            s.Write (toPlayerId);
            s.Write (toKey ?? string.Empty);
            return s.ToArraySegment ();
        }
    }

    // ---- server → client ---------------------------------------------------------

    /// <summary>Trailer of a successful <see cref="JoinAsPlayerResponse"/> from servers 0.6.0+.</summary>
    public sealed class JoinExtra {
        /// <summary>Features of the node hosting the room.</summary>
        public readonly string[] Features;
        /// <summary>"" unless you joined with <see cref="JoinFlags.Resume"/> and the node has "resume". Keep it private.</summary>
        public readonly string ResumeCredential;
        public readonly ushort ResumeWindowMs;

        public JoinExtra (string[] features, string resumeCredential, ushort resumeWindowMs) {
            Features = features ?? Array.Empty<string> ();
            ResumeCredential = resumeCredential ?? string.Empty;
            ResumeWindowMs = resumeWindowMs;
        }

        internal static JoinExtra Read (SyncVerseStream s) {
            int n = s.ReadByte ();
            var features = new string[n];
            for (int i = 0; i < n; i++) features[i] = s.ReadString ();
            return new JoinExtra (features, s.ReadString (), s.ReadUInt16 ());
        }

        internal void Write (SyncVerseStream s) {
            int n = Math.Min (Features.Length, 255);
            s.Write ((byte) n);
            for (int i = 0; i < n; i++) s.Write (Features[i] ?? string.Empty);
            s.Write (ResumeCredential);
            s.Write (ResumeWindowMs);
        }
    }


    public sealed class JoinAsPlayerResponse : RoomMessage {
        public readonly JoinAsPlayerResponseStatus Status;
        public readonly ushort MasterClientId;
        public readonly bool IsOpen;
        public readonly bool IsVisible;
        public readonly StringDictionary Props;
        public readonly StringDictionary PublicProps;
        /// <summary>Your player id (same as OwnerId). 0 on failure.</summary>
        public ushort PlayerId => OwnerId;
        /// <summary>Server 0.6.0+ trailer (success only); null from older servers.</summary>
        public JoinExtra Extra { get; internal set; }

        public JoinAsPlayerResponse (ushort ownerId, JoinAsPlayerResponseStatus status, ushort masterClientId, bool isOpen, bool isVisible, StringDictionary props, StringDictionary publicProps)
            : base (RoomMessageType.JoinAsPlayerResponse, ownerId) {
            Status = status; MasterClientId = masterClientId; IsOpen = isOpen; IsVisible = isVisible; Props = props; PublicProps = publicProps;
        }

        public static ArraySegment<byte> Encode (ushort ownerId, JoinAsPlayerResponseStatus status, ushort masterClientId, bool isOpen, bool isVisible, StringDictionary props, StringDictionary publicProps) {
            var s = BeginWrite (RoomMessageType.JoinAsPlayerResponse, ownerId);
            s.Write ((ushort) status);
            s.Write (masterClientId);
            s.Write (isOpen);
            s.Write (isVisible);
            StringDictionary.Write (s, props);
            StringDictionary.Write (s, publicProps);
            return s.ToArraySegment ();
        }

        public static ArraySegment<byte> Encode (ushort ownerId, JoinAsPlayerResponseStatus status, ushort masterClientId, bool isOpen, bool isVisible, StringDictionary props, StringDictionary publicProps, JoinExtra extra) {
            var s = BeginWrite (RoomMessageType.JoinAsPlayerResponse, ownerId);
            s.Write ((ushort) status);
            s.Write (masterClientId);
            s.Write (isOpen);
            s.Write (isVisible);
            StringDictionary.Write (s, props);
            StringDictionary.Write (s, publicProps);
            extra?.Write (s);
            return s.ToArraySegment ();
        }
    }

    /// <summary>Answer to <see cref="ResumeRequest"/>. On Ok the snapshot follows and ends with your own PlayerConnectionEvent(Resumed). Props are full, not deltas.</summary>
    public sealed class ResumeResponse : RoomMessage {
        public readonly ResumeStatus Status;
        public readonly ushort MasterClientId;
        public readonly bool IsOpen;
        public readonly bool IsVisible;
        public readonly StringDictionary Props;
        public readonly StringDictionary PublicProps;
        /// <summary>The next credential (single use; "" unless Ok).</summary>
        public readonly string Credential;
        public readonly ushort ResumeWindowMs;

        public ResumeResponse (ushort ownerId, ResumeStatus status, ushort masterClientId, bool isOpen, bool isVisible, StringDictionary props, StringDictionary publicProps, string credential, ushort resumeWindowMs)
            : base (RoomMessageType.ResumeResponse, ownerId) {
            Status = status; MasterClientId = masterClientId; IsOpen = isOpen; IsVisible = isVisible; Props = props; PublicProps = publicProps; Credential = credential; ResumeWindowMs = resumeWindowMs;
        }

        public static ArraySegment<byte> Encode (ushort ownerId, ResumeStatus status, ushort masterClientId, bool isOpen, bool isVisible, StringDictionary props, StringDictionary publicProps, string credential, ushort resumeWindowMs) {
            var s = BeginWrite (RoomMessageType.ResumeResponse, ownerId);
            s.Write ((byte) status);
            s.Write (masterClientId);
            s.Write (isOpen);
            s.Write (isVisible);
            StringDictionary.Write (s, props);
            StringDictionary.Write (s, publicProps);
            s.Write (credential ?? string.Empty);
            s.Write (resumeWindowMs);
            return s.ToArraySegment ();
        }
    }

    /// <summary>OwnerId = the player whose socket dropped (Suspended) or came back (Resumed).</summary>
    public sealed class PlayerConnectionEvent : RoomMessage {
        public ushort PlayerId => OwnerId;
        public readonly PlayerConnectionState State;
        public PlayerConnectionEvent (ushort playerId, PlayerConnectionState state) : base (RoomMessageType.PlayerConnectionEvent, playerId) { State = state; }

        public static ArraySegment<byte> Encode (ushort playerId, PlayerConnectionState state) {
            var s = BeginWrite (RoomMessageType.PlayerConnectionEvent, playerId);
            s.Write ((byte) state);
            return s.ToArraySegment ();
        }
    }

    /// <summary>
    /// Server-held token event (CONTRACT §2.15). OwnerId = the actor (0 for Expired / HolderGone / State).
    /// HolderId/HolderKey/Deadline describe the token after the event (Deadline 0 = disarmed); FromId/FromKey the previous
    /// holder (Pass), the holder at expiry (Expired), the leaver (HolderGone) or the sender (Rejected). ServerTime is the
    /// server clock of <see cref="PongResponse"/> when the server judged it.
    /// </summary>
    public sealed class TokenEvent : RoomMessage {
        /// <summary>HolderId meaning "whoever is master client" (bots run by the master).</summary>
        public const ushort HolderMaster = 0xFFFF;

        public readonly TokenEventKind Kind;
        public readonly TokenRejectReason Reason;
        public readonly ushort TokenId;
        public readonly ushort HolderId;
        public readonly string HolderKey;
        public readonly ushort FromId;
        public readonly string FromKey;
        public readonly uint ServerTime;
        public readonly uint Deadline;
        public ushort ActorId => OwnerId;

        public TokenEvent (ushort actorId, TokenEventKind kind, TokenRejectReason reason, ushort tokenId, ushort holderId, string holderKey, ushort fromId, string fromKey, uint serverTime, uint deadline)
            : base (RoomMessageType.TokenEvent, actorId) {
            Kind = kind; Reason = reason; TokenId = tokenId; HolderId = holderId; HolderKey = holderKey; FromId = fromId; FromKey = fromKey; ServerTime = serverTime; Deadline = deadline;
        }

        public static ArraySegment<byte> Encode (ushort actorId, TokenEventKind kind, TokenRejectReason reason, ushort tokenId, ushort holderId, string holderKey, ushort fromId, string fromKey, uint serverTime, uint deadline) {
            var s = BeginWrite (RoomMessageType.TokenEvent, actorId);
            s.Write ((byte) kind);
            s.Write ((byte) reason);
            s.Write (tokenId);
            s.Write (holderId);
            s.Write (holderKey ?? string.Empty);
            s.Write (fromId);
            s.Write (fromKey ?? string.Empty);
            s.Write (serverTime);
            s.Write (deadline);
            return s.ToArraySegment ();
        }
    }

    public readonly struct PlayerRtt {
        public readonly ushort PlayerId;
        public readonly ushort RttMs;
        public PlayerRtt (ushort playerId, ushort rttMs) { PlayerId = playerId; RttMs = rttMs; }
    }

    /// <summary>Server-measured RTT of every connected player (feature "rtt").</summary>
    public sealed class PlayerRttEvent : RoomMessage {
        public readonly PlayerRtt[] Rtts;
        public PlayerRttEvent (PlayerRtt[] rtts) : base (RoomMessageType.PlayerRttEvent, 0) { Rtts = rtts ?? Array.Empty<PlayerRtt> (); }

        public static ArraySegment<byte> Encode (PlayerRtt[] rtts) {
            var s = BeginWrite (RoomMessageType.PlayerRttEvent, 0);
            int n = rtts == null ? 0 : Math.Min (rtts.Length, 255);
            s.Write ((byte) n);
            for (int i = 0; i < n; i++) {
                s.Write (rtts[i].PlayerId);
                s.Write (rtts[i].RttMs);
            }
            return s.ToArraySegment ();
        }
    }

    public sealed class PlayerJoinedEvent : RoomMessage {
        public readonly string Name;
        public readonly StringDictionary Props;
        public PlayerJoinedEvent (ushort ownerId, string name, StringDictionary props) : base (RoomMessageType.PlayerJoinedEvent, ownerId) { Name = name; Props = props; }

        public static ArraySegment<byte> Encode (ushort ownerId, string name, StringDictionary props) {
            var s = BeginWrite (RoomMessageType.PlayerJoinedEvent, ownerId);
            s.Write (name ?? string.Empty);
            StringDictionary.Write (s, props);
            return s.ToArraySegment ();
        }
    }

    /// <summary>PlayerPropsUpdatedEvent / RoomPropsUpdatedEvent / RoomPublicPropsUpdatedEvent. Props are a delta.</summary>
    public sealed class PropsUpdatedEvent : RoomMessage {
        public readonly StringDictionary Props;
        public PropsUpdatedEvent (RoomMessageType type, ushort ownerId, StringDictionary props) : base (type, ownerId) { Props = props; }

        public static ArraySegment<byte> Encode (RoomMessageType type, ushort ownerId, StringDictionary props) {
            var s = BeginWrite (type, ownerId);
            StringDictionary.Write (s, props);
            return s.ToArraySegment ();
        }
    }

    public sealed class PlayerLeftEvent : RoomMessage {
        public PlayerLeftEvent (ushort ownerId) : base (RoomMessageType.PlayerLeftEvent, ownerId) { }
        public static ArraySegment<byte> Encode (ushort ownerId) { return BeginWrite (RoomMessageType.PlayerLeftEvent, ownerId).ToArraySegment (); }
    }

    public sealed class MasterClientChangedEvent : RoomMessage {
        public ushort NewMasterId => OwnerId;
        public MasterClientChangedEvent (ushort newMasterId) : base (RoomMessageType.MasterClientChangedEvent, newMasterId) { }
        public static ArraySegment<byte> Encode (ushort newMasterId) { return BeginWrite (RoomMessageType.MasterClientChangedEvent, newMasterId).ToArraySegment (); }
    }

    public sealed class OwnershipChangedEvent : RoomMessage {
        public readonly uint ViewId;
        public readonly ushort PreviousOwnerId;
        public ushort NewOwnerId => OwnerId;
        public OwnershipChangedEvent (ushort newOwnerId, uint viewId, ushort previousOwnerId) : base (RoomMessageType.OwnershipChangedEvent, newOwnerId) { ViewId = viewId; PreviousOwnerId = previousOwnerId; }

        public static ArraySegment<byte> Encode (ushort newOwnerId, uint viewId, ushort previousOwnerId) {
            var s = BeginWrite (RoomMessageType.OwnershipChangedEvent, newOwnerId);
            s.Write (viewId);
            s.Write (previousOwnerId);
            return s.ToArraySegment ();
        }
    }

    public sealed class RoomOptionsChangedEvent : RoomMessage {
        public readonly bool IsOpen;
        public readonly bool IsVisible;
        public RoomOptionsChangedEvent (ushort ownerId, bool isOpen, bool isVisible) : base (RoomMessageType.RoomOptionsChangedEvent, ownerId) { IsOpen = isOpen; IsVisible = isVisible; }

        public static ArraySegment<byte> Encode (ushort ownerId, bool isOpen, bool isVisible) {
            var s = BeginWrite (RoomMessageType.RoomOptionsChangedEvent, ownerId);
            s.Write (isOpen);
            s.Write (isVisible);
            return s.ToArraySegment ();
        }
    }

    public sealed class OwnershipRequestedEvent : RoomMessage {
        public readonly uint ViewId;
        public ushort RequesterId => OwnerId;
        public OwnershipRequestedEvent (ushort requesterId, uint viewId) : base (RoomMessageType.OwnershipRequestedEvent, requesterId) { ViewId = viewId; }

        public static ArraySegment<byte> Encode (ushort requesterId, uint viewId) {
            var s = BeginWrite (RoomMessageType.OwnershipRequestedEvent, requesterId);
            s.Write (viewId);
            return s.ToArraySegment ();
        }
    }

    public sealed class ErrorEvent : RoomMessage {
        public readonly RoomErrorCode Code;
        public readonly string Message;
        public ErrorEvent (RoomErrorCode code, string message) : base (RoomMessageType.ErrorEvent, 0) { Code = code; Message = message; }

        public static ArraySegment<byte> Encode (RoomErrorCode code, string message) {
            var s = BeginWrite (RoomMessageType.ErrorEvent, 0);
            s.Write ((ushort) code);
            s.Write (message ?? string.Empty);
            return s.ToArraySegment ();
        }
    }

    /// <summary>You were kicked by the master client (OwnerId). The server closes the socket (4009) right after.</summary>
    public sealed class KickedEvent : RoomMessage {
        public ushort KickerId => OwnerId;
        public readonly byte Reason;
        /// <summary>How long the room refuses your join (status Kicked). 0 = you may rejoin at once.</summary>
        public readonly uint RejoinBlockedSeconds;
        public KickedEvent (ushort kickerId, byte reason, uint rejoinBlockedSeconds) : base (RoomMessageType.KickedEvent, kickerId) { Reason = reason; RejoinBlockedSeconds = rejoinBlockedSeconds; }

        public static ArraySegment<byte> Encode (ushort kickerId, byte reason, uint rejoinBlockedSeconds) {
            var s = BeginWrite (RoomMessageType.KickedEvent, kickerId);
            s.Write (reason);
            s.Write (rejoinBlockedSeconds);
            return s.ToArraySegment ();
        }
    }

    // ---- view messages -----------------------------------------------------------

    /// <summary>Destroy / Unreliable / Reliable (and the base for Instantiate and RPCs): header + u32 viewId + payload.</summary>
    public class ViewMessage : RoomMessage {
        public readonly uint ViewId;
        /// <summary>Opaque payload after the view header. A view into the received frame.</summary>
        public readonly ArraySegment<byte> Payload;

        public ViewMessage (RoomMessageType type, ushort ownerId, uint viewId, ArraySegment<byte> payload) : base (type, ownerId) { ViewId = viewId; Payload = payload; }

        public static ArraySegment<byte> Encode (RoomMessageType type, ushort ownerId, uint viewId, ArraySegment<byte> payload) {
            var s = BeginWrite (type, ownerId, viewId);
            s.WriteRaw (payload);
            return s.ToArraySegment ();
        }

        public static ArraySegment<byte> EncodeDestroy (ushort ownerId, uint viewId) {
            return BeginWrite (RoomMessageType.Destroy, ownerId, viewId).ToArraySegment ();
        }
    }

    public sealed class InstantiateMessage : ViewMessage {
        public readonly OwnershipMode Mode;
        public readonly string Prefab;
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        /// <summary>Optional instantiation data (view into the frame; copy if you keep it).</summary>
        public readonly ArraySegment<byte> Data;

        public InstantiateMessage (ushort ownerId, uint viewId, OwnershipMode mode, string prefab, Vector3 position, Quaternion rotation, ArraySegment<byte> data)
            : base (RoomMessageType.Instantiate, ownerId, viewId, default) {
            Mode = mode; Prefab = prefab; Position = position; Rotation = rotation; Data = data;
        }

        public static ArraySegment<byte> Encode (ushort ownerId, uint viewId, OwnershipMode mode, string prefab, Vector3 position, Quaternion rotation, ArraySegment<byte> data) {
            var s = BeginWrite (RoomMessageType.Instantiate, ownerId, viewId);
            s.Write ((byte) mode);
            s.Write (prefab ?? string.Empty);
            s.Write (position);
            s.Write (rotation);
            s.WriteBytes (data);
            return s.ToArraySegment ();
        }
    }

    public sealed class RpcMessage : ViewMessage {
        public readonly RpcWireTarget Targets;
        /// <summary>Only meaningful when Targets == Player.</summary>
        public readonly ushort TargetPlayerId;
        public readonly string Method;
        /// <summary>Tagged argument list (see <see cref="RpcArgs"/>). View into the frame.</summary>
        public readonly ArraySegment<byte> Args;

        public bool IsBuffered => Type != RoomMessageType.ReliableRPC;

        public RpcMessage (RoomMessageType type, ushort ownerId, uint viewId, RpcWireTarget targets, ushort targetPlayerId, string method, ArraySegment<byte> args)
            : base (type, ownerId, viewId, default) {
            Targets = targets; TargetPlayerId = targetPlayerId; Method = method; Args = args;
        }

        public object[] ReadArgs () {
            return RpcArgs.Read (new SyncVerseStream (Args));
        }

        public static ArraySegment<byte> Encode (RoomMessageType type, ushort ownerId, uint viewId, RpcWireTarget targets, ushort targetPlayerId, string method, object[] args) {
            var s = BeginWrite (type, ownerId, viewId);
            s.Write ((byte) targets);
            if (targets == RpcWireTarget.Player) s.Write (targetPlayerId);
            s.Write (method ?? string.Empty);
            RpcArgs.Write (s, args);
            return s.ToArraySegment ();
        }
    }

    public sealed class UnknownRoomMessage : RoomMessage {
        public readonly ArraySegment<byte> Body;
        public UnknownRoomMessage (RoomMessageType type, ushort ownerId, ArraySegment<byte> body) : base (type, ownerId) { Body = body; }
    }
}
