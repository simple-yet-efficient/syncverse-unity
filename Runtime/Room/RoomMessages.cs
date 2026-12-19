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
                case RoomMessageType.JoinAsPlayerRequest: return new JoinAsPlayerRequest (s.ReadString (), StringDictionary.Read (s));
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

                case RoomMessageType.JoinAsPlayerResponse:
                    return new JoinAsPlayerResponse (ownerId, (JoinAsPlayerResponseStatus) s.ReadUInt16 (), s.ReadUInt16 (), s.ReadBool (), s.ReadBool (), StringDictionary.Read (s), StringDictionary.Read (s));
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
        public JoinAsPlayerRequest (string name, StringDictionary props) : base (RoomMessageType.JoinAsPlayerRequest, 0) { Name = name; Props = props; }

        public static ArraySegment<byte> Encode (string name, StringDictionary props) {
            var s = BeginWrite (RoomMessageType.JoinAsPlayerRequest, 0);
            s.Write (name ?? string.Empty);
            StringDictionary.Write (s, props);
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

    // ---- server → client ---------------------------------------------------------

    public sealed class JoinAsPlayerResponse : RoomMessage {
        public readonly JoinAsPlayerResponseStatus Status;
        public readonly ushort MasterClientId;
        public readonly bool IsOpen;
        public readonly bool IsVisible;
        public readonly StringDictionary Props;
        public readonly StringDictionary PublicProps;
        /// <summary>Your player id (same as OwnerId). 0 on failure.</summary>
        public ushort PlayerId => OwnerId;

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

        public bool IsBuffered => Type == RoomMessageType.BufferedRPC || Type == RoomMessageType.LastBufferedRPC;
        /// <summary>Sent with <see cref="Delivery.Fast"/>: may arrive late, out of order, twice, or not at all.</summary>
        public bool IsFast => Type == RoomMessageType.UnreliableRPC;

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
