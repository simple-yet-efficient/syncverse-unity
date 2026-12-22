using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SyncVerse.Tests {
    /// <summary>
    /// Golden-frame tests shared with the server (syncverse-server: test/vectors/rooms.json). Every vector must
    /// decode to the declared fields and re-encode to the identical bytes.
    /// </summary>
    public class VectorTests {
        static JObject vectors;

        static JObject Vectors {
            get {
                if (vectors != null) return vectors;
                string path = FindVectorsFile ();
                Assert.IsTrue (path != null && File.Exists (path), "rooms.json missing; run `npm run vectors` in the server and copy test/vectors/rooms.json to this package's Tests/Editor/");
                vectors = JObject.Parse (File.ReadAllText (path));
                return vectors;
            }
        }

        /// <summary>Inside Unity: in the package. Outside (Tools~/CompileCheck): SYNCVERSE_VECTORS or a walk up from the test assembly.</summary>
        static string FindVectorsFile () {
            const string relative = "Tests/Editor/rooms.json";
            string env = Environment.GetEnvironmentVariable ("SYNCVERSE_VECTORS");
            if (!string.IsNullOrEmpty (env)) return env;
            var dir = new DirectoryInfo (AppContext.BaseDirectory);
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent) {
                string candidate = Path.Combine (dir.FullName, relative);
                if (File.Exists (candidate)) return candidate;
            }
            try {
                return InsideUnity ();
            } catch {
                return null;
            }
        }

        // Separate method: outside Unity the JIT throws on resolving the Application.dataPath internal call, and that
        // must happen inside the try above rather than while compiling FindVectorsFile itself.
        [System.Runtime.CompilerServices.MethodImpl (System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static string InsideUnity () {
            // Unity maps the virtual Packages/<name> path to wherever the package lives (git cache, local folder, embedded).
            string inPackage = Path.GetFullPath ("Packages/com.syncverse.unity/Tests/Editor/rooms.json");
            if (File.Exists (inPackage)) return inPackage;
            return Path.Combine (Application.dataPath, "SyncVerse/Tests/Editor/rooms.json");
        }

        static byte[] Hex (string hex) {
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte (hex.Substring (i * 2, 2), 16);
            return bytes;
        }

        static string Hex (ArraySegment<byte> seg) {
            var sb = new System.Text.StringBuilder (seg.Count * 2);
            for (int i = 0; i < seg.Count; i++) sb.Append (seg.Array[seg.Offset + i].ToString ("x2"));
            return sb.ToString ();
        }

        static StringDictionary Dict (JToken token) {
            var d = new StringDictionary ();
            if (token is JObject obj) foreach (var p in obj.Properties ()) d[p.Name] = p.Value.ToString ();
            return d;
        }

        static IEnumerable<TestCaseData> RoomVectors () {
            foreach (var v in Vectors["room"]) yield return new TestCaseData (v).SetName ("Room_" + v.Value<string> ("name"));
        }

        [Test]
        public void ProtocolVersionMatches () {
            Assert.AreEqual (Protocol.Version, Vectors.Value<int> ("protocol"));
        }

        [Test, TestCaseSource (nameof (RoomVectors))]
        public void RoomVectorDecodesAndReEncodes (JToken vector) {
            var frame = Hex (vector.Value<string> ("hex"));
            var expected = (JObject) vector["decoded"];
            var msg = RoomMessage.Decode (new ArraySegment<byte> (frame));

            Assert.AreEqual ((RoomMessageType) expected.Value<int> ("type"), msg.Type, "type");
            Assert.AreEqual (expected.Value<int> ("ownerId"), msg.OwnerId, "ownerId");

            ArraySegment<byte> encoded;
            switch (msg) {
                case JoinAsPlayerRequest m:
                    Assert.AreEqual (expected.Value<string> ("name"), m.Name);
                    CollectionAssert.AreEquivalent (Dict (expected["props"]), m.Props);
                    Assert.AreEqual ((JoinFlags) (expected["flags"] != null ? expected.Value<int> ("flags") : 0), m.Flags);
                    encoded = JoinAsPlayerRequest.Encode (m.Name, m.Props, m.Flags);
                    break;
                case PropsRequest m:
                    CollectionAssert.AreEquivalent (Dict (expected["props"]), m.Props);
                    encoded = PropsRequest.Encode (m.Type, m.OwnerId, m.Props);
                    break;
                case LeaveRequest m:
                    encoded = LeaveRequest.Encode (m.OwnerId);
                    break;
                case TransferOwnershipRequest m:
                    Assert.AreEqual (expected.Value<uint> ("viewId"), m.ViewId);
                    Assert.AreEqual (expected.Value<int> ("newOwnerId"), m.NewOwnerId);
                    encoded = TransferOwnershipRequest.Encode (m.OwnerId, m.ViewId, m.NewOwnerId);
                    break;
                case RequestOwnershipRequest m:
                    Assert.AreEqual (expected.Value<uint> ("viewId"), m.ViewId);
                    encoded = RequestOwnershipRequest.Encode (m.OwnerId, m.ViewId);
                    break;
                case SetRoomOptionsRequest m:
                    Assert.AreEqual (expected.Value<bool> ("isOpen"), m.IsOpen);
                    Assert.AreEqual (expected.Value<bool> ("isVisible"), m.IsVisible);
                    encoded = SetRoomOptionsRequest.Encode (m.OwnerId, m.IsOpen, m.IsVisible);
                    break;
                case PingRequest m:
                    Assert.AreEqual (expected.Value<uint> ("clientTime"), m.ClientTime);
                    Assert.AreEqual (expected["lastRttMs"] != null ? expected.Value<int> ("lastRttMs") : -1, m.LastRttMs);
                    encoded = PingRequest.Encode (m.OwnerId, m.ClientTime, m.LastRttMs);
                    break;
                case PongResponse m:
                    Assert.AreEqual (expected.Value<uint> ("clientTime"), m.ClientTime);
                    Assert.AreEqual (expected.Value<uint> ("serverTime"), m.ServerTime);
                    encoded = PongResponse.Encode (m.OwnerId, m.ClientTime, m.ServerTime);
                    break;
                case VoiceGrantRequest m:
                    Assert.AreEqual (expected.Value<uint> ("requestId"), m.RequestId);
                    encoded = VoiceGrantRequest.Encode (m.OwnerId, m.RequestId);
                    break;
                case VoiceGrantResponse m:
                    Assert.AreEqual (expected.Value<uint> ("requestId"), m.RequestId);
                    Assert.AreEqual ((VoiceGrantStatus) expected.Value<int> ("status"), m.Status);
                    Assert.AreEqual (expected.Value<string> ("grant"), m.Grant);
                    encoded = VoiceGrantResponse.Encode (m.OwnerId, m.RequestId, m.Status, m.Grant);
                    break;
                case DatagramBindRequest m:
                    Assert.AreEqual (expected.Value<uint> ("requestId"), m.RequestId);
                    encoded = DatagramBindRequest.Encode (m.OwnerId, m.RequestId);
                    break;
                case DatagramBindResponse m:
                    Assert.AreEqual (expected.Value<uint> ("requestId"), m.RequestId);
                    Assert.AreEqual ((DatagramBindStatus) expected.Value<int> ("status"), m.Status);
                    Assert.AreEqual (expected.Value<string> ("url"), m.Url);
                    Assert.AreEqual (expected.Value<string> ("token"), m.Token);
                    Assert.AreEqual (expected.Value<int> ("maxDatagramSize"), m.MaxDatagramSize);
                    Assert.AreEqual (expected.Value<string> ("certHash"), m.CertHash);
                    Assert.AreEqual ((DatagramTransport) expected.Value<int> ("transports"), m.Transports);
                    encoded = DatagramBindResponse.Encode (m.OwnerId, m.RequestId, m.Status, m.Url, m.Token, m.MaxDatagramSize, m.CertHash, m.Transports);
                    break;
                case KickPlayerRequest m:
                    Assert.AreEqual (expected.Value<int> ("targetPlayerId"), m.TargetPlayerId);
                    Assert.AreEqual (expected.Value<int> ("reason"), m.Reason);
                    encoded = KickPlayerRequest.Encode (m.OwnerId, m.TargetPlayerId, m.Reason);
                    break;
                case SetMasterClientRequest m:
                    Assert.AreEqual (expected.Value<int> ("newMasterId"), m.NewMasterId);
                    encoded = SetMasterClientRequest.Encode (m.OwnerId, m.NewMasterId);
                    break;
                case KickedEvent m:
                    Assert.AreEqual (expected.Value<int> ("reason"), m.Reason);
                    Assert.AreEqual (expected.Value<uint> ("rejoinBlockedSeconds"), m.RejoinBlockedSeconds);
                    encoded = KickedEvent.Encode (m.KickerId, m.Reason, m.RejoinBlockedSeconds);
                    break;
                case JoinAsPlayerResponse m:
                    Assert.AreEqual ((JoinAsPlayerResponseStatus) expected.Value<int> ("status"), m.Status);
                    Assert.AreEqual (expected.Value<int> ("masterClientId"), m.MasterClientId);
                    Assert.AreEqual (expected.Value<bool> ("isOpen"), m.IsOpen);
                    Assert.AreEqual (expected.Value<bool> ("isVisible"), m.IsVisible);
                    CollectionAssert.AreEquivalent (Dict (expected["props"]), m.Props);
                    CollectionAssert.AreEquivalent (Dict (expected["publicProps"]), m.PublicProps);
                    if (expected["extra"] is JObject extra) {
                        Assert.IsNotNull (m.Extra, "extra");
                        CollectionAssert.AreEqual (extra["features"].ToObject<string[]> (), m.Extra.Features);
                        Assert.AreEqual (extra.Value<string> ("resumeCredential"), m.Extra.ResumeCredential);
                        Assert.AreEqual (extra.Value<int> ("resumeWindowMs"), m.Extra.ResumeWindowMs);
                    } else {
                        Assert.IsNull (m.Extra, "extra");
                    }
                    encoded = JoinAsPlayerResponse.Encode (m.OwnerId, m.Status, m.MasterClientId, m.IsOpen, m.IsVisible, m.Props, m.PublicProps, m.Extra);
                    break;
                case ResumeRequest m:
                    Assert.AreEqual (expected.Value<string> ("credential"), m.Credential);
                    encoded = ResumeRequest.Encode (m.OwnerId, m.Credential);
                    break;
                case ResumeResponse m:
                    Assert.AreEqual ((ResumeStatus) expected.Value<int> ("status"), m.Status);
                    Assert.AreEqual (expected.Value<int> ("masterClientId"), m.MasterClientId);
                    Assert.AreEqual (expected.Value<bool> ("isOpen"), m.IsOpen);
                    Assert.AreEqual (expected.Value<bool> ("isVisible"), m.IsVisible);
                    CollectionAssert.AreEquivalent (Dict (expected["props"]), m.Props);
                    CollectionAssert.AreEquivalent (Dict (expected["publicProps"]), m.PublicProps);
                    Assert.AreEqual (expected.Value<string> ("credential"), m.Credential);
                    Assert.AreEqual (expected.Value<int> ("resumeWindowMs"), m.ResumeWindowMs);
                    encoded = ResumeResponse.Encode (m.OwnerId, m.Status, m.MasterClientId, m.IsOpen, m.IsVisible, m.Props, m.PublicProps, m.Credential, m.ResumeWindowMs);
                    break;
                case PlayerConnectionEvent m:
                    Assert.AreEqual ((PlayerConnectionState) expected.Value<int> ("state"), m.State);
                    encoded = PlayerConnectionEvent.Encode (m.PlayerId, m.State);
                    break;
                case TokenSetRequest m:
                    Assert.AreEqual (expected.Value<int> ("tokenId"), m.TokenId);
                    Assert.AreEqual (expected.Value<int> ("holderId"), m.HolderId);
                    Assert.AreEqual (expected.Value<string> ("holderKey"), m.HolderKey);
                    Assert.AreEqual (expected.Value<uint> ("deadline"), m.Deadline);
                    Assert.AreEqual (expected.Value<int> ("catchGraceMs"), m.CatchGraceMs);
                    Assert.AreEqual (expected.Value<int> ("maxExtendMs"), m.MaxExtendMs);
                    encoded = TokenSetRequest.Encode (m.OwnerId, m.TokenId, m.HolderId, m.HolderKey, m.Deadline, m.CatchGraceMs, m.MaxExtendMs);
                    break;
                case TokenPassRequest m:
                    Assert.AreEqual (expected.Value<int> ("tokenId"), m.TokenId);
                    Assert.AreEqual (expected.Value<string> ("fromKey"), m.FromKey);
                    Assert.AreEqual (expected.Value<int> ("toPlayerId"), m.ToPlayerId);
                    Assert.AreEqual (expected.Value<string> ("toKey"), m.ToKey);
                    encoded = TokenPassRequest.Encode (m.OwnerId, m.TokenId, m.FromKey, m.ToPlayerId, m.ToKey);
                    break;
                case TokenEvent m:
                    Assert.AreEqual ((TokenEventKind) expected.Value<int> ("kind"), m.Kind);
                    Assert.AreEqual ((TokenRejectReason) expected.Value<int> ("reason"), m.Reason);
                    Assert.AreEqual (expected.Value<int> ("tokenId"), m.TokenId);
                    Assert.AreEqual (expected.Value<int> ("holderId"), m.HolderId);
                    Assert.AreEqual (expected.Value<string> ("holderKey"), m.HolderKey);
                    Assert.AreEqual (expected.Value<int> ("fromId"), m.FromId);
                    Assert.AreEqual (expected.Value<string> ("fromKey"), m.FromKey);
                    Assert.AreEqual (expected.Value<uint> ("serverTime"), m.ServerTime);
                    Assert.AreEqual (expected.Value<uint> ("deadline"), m.Deadline);
                    encoded = TokenEvent.Encode (m.ActorId, m.Kind, m.Reason, m.TokenId, m.HolderId, m.HolderKey, m.FromId, m.FromKey, m.ServerTime, m.Deadline);
                    break;
                case PlayerRttEvent m: {
                    var rtts = (JArray) expected["rtts"];
                    Assert.AreEqual (rtts.Count, m.Rtts.Length, "rtt count");
                    for (int i = 0; i < rtts.Count; i++) {
                        Assert.AreEqual (rtts[i].Value<int> ("playerId"), m.Rtts[i].PlayerId);
                        Assert.AreEqual (rtts[i].Value<int> ("rttMs"), m.Rtts[i].RttMs);
                    }
                    encoded = PlayerRttEvent.Encode (m.Rtts);
                    break;
                }
                case PlayerJoinedEvent m:
                    Assert.AreEqual (expected.Value<string> ("name"), m.Name);
                    CollectionAssert.AreEquivalent (Dict (expected["props"]), m.Props);
                    encoded = PlayerJoinedEvent.Encode (m.OwnerId, m.Name, m.Props);
                    break;
                case PropsUpdatedEvent m:
                    CollectionAssert.AreEquivalent (Dict (expected["props"]), m.Props);
                    encoded = PropsUpdatedEvent.Encode (m.Type, m.OwnerId, m.Props);
                    break;
                case PlayerLeftEvent m:
                    encoded = PlayerLeftEvent.Encode (m.OwnerId);
                    break;
                case MasterClientChangedEvent m:
                    encoded = MasterClientChangedEvent.Encode (m.NewMasterId);
                    break;
                case OwnershipChangedEvent m:
                    Assert.AreEqual (expected.Value<uint> ("viewId"), m.ViewId);
                    Assert.AreEqual (expected.Value<int> ("previousOwnerId"), m.PreviousOwnerId);
                    encoded = OwnershipChangedEvent.Encode (m.NewOwnerId, m.ViewId, m.PreviousOwnerId);
                    break;
                case RoomOptionsChangedEvent m:
                    Assert.AreEqual (expected.Value<bool> ("isOpen"), m.IsOpen);
                    Assert.AreEqual (expected.Value<bool> ("isVisible"), m.IsVisible);
                    encoded = RoomOptionsChangedEvent.Encode (m.OwnerId, m.IsOpen, m.IsVisible);
                    break;
                case OwnershipRequestedEvent m:
                    Assert.AreEqual (expected.Value<uint> ("viewId"), m.ViewId);
                    encoded = OwnershipRequestedEvent.Encode (m.RequesterId, m.ViewId);
                    break;
                case ErrorEvent m:
                    Assert.AreEqual ((RoomErrorCode) expected.Value<int> ("code"), m.Code);
                    Assert.AreEqual (expected.Value<string> ("message"), m.Message);
                    encoded = ErrorEvent.Encode (m.Code, m.Message);
                    break;
                case InstantiateMessage m: {
                    Assert.AreEqual (expected.Value<uint> ("viewId"), m.ViewId);
                    Assert.AreEqual ((OwnershipMode) expected.Value<int> ("ownershipMode"), m.Mode);
                    Assert.AreEqual (expected.Value<string> ("prefab"), m.Prefab);
                    var pos = expected["position"].ToObject<float[]> ();
                    var rot = expected["rotation"].ToObject<float[]> ();
                    Assert.AreEqual (new Vector3 (pos[0], pos[1], pos[2]), m.Position);
                    Assert.AreEqual (new Quaternion (rot[0], rot[1], rot[2], rot[3]), m.Rotation);
                    Assert.AreEqual (expected.Value<string> ("data"), Hex (m.Data));
                    encoded = InstantiateMessage.Encode (m.OwnerId, m.ViewId, m.Mode, m.Prefab, m.Position, m.Rotation, m.Data);
                    break;
                }
                case RpcMessage m: {
                    Assert.AreEqual (expected.Value<uint> ("viewId"), m.ViewId);
                    Assert.AreEqual ((RpcWireTarget) expected.Value<int> ("targets"), m.Targets);
                    Assert.AreEqual (expected.Value<int> ("targetPlayerId"), m.TargetPlayerId);
                    Assert.AreEqual (expected.Value<string> ("method"), m.Method);
                    Assert.AreEqual (expected.Value<string> ("args"), Hex (m.Args));
                    var args = m.ReadArgs ();
                    var argValues = (JArray) expected["argValues"];
                    Assert.AreEqual (argValues.Count, args.Length, "arg count");
                    for (int i = 0; i < args.Length; i++) Assert.AreEqual (argValues[i].ToString (), args[i].ToString (), $"arg {i}");
                    encoded = RpcMessage.Encode (m.Type, m.OwnerId, m.ViewId, m.Targets, m.TargetPlayerId, m.Method, args);
                    break;
                }
                case ViewMessage m:
                    Assert.AreEqual (expected.Value<uint> ("viewId"), m.ViewId);
                    Assert.AreEqual (expected.Value<string> ("payload") ?? string.Empty, Hex (m.Payload));
                    encoded = m.Type == RoomMessageType.Destroy ? ViewMessage.EncodeDestroy (m.OwnerId, m.ViewId) : ViewMessage.Encode (m.Type, m.OwnerId, m.ViewId, m.Payload);
                    break;
                default:
                    Assert.Fail ("unexpected message class " + msg.GetType ().Name);
                    return;
            }
            Assert.AreEqual (vector.Value<string> ("hex"), Hex (encoded), "re-encoded bytes");
        }

        static IEnumerable<TestCaseData> MasterVectors () {
            foreach (var v in Vectors["master"]) yield return new TestCaseData (v).SetName ("Master_" + v.Value<string> ("name"));
        }

        [Test, TestCaseSource (nameof (MasterVectors))]
        public void MasterVectorParsesAndReSerializes (JToken vector) {
            var json = vector["json"];
            var msg = MasterMessage.Parse (json.ToString ());
            Assert.IsNotNull (msg, "parsed");
            Assert.AreEqual ((MasterMessageType) json.Value<int> ("type"), msg.Type);
            // Round trip: every property the server sent must survive our DTOs.
            var back = JObject.Parse (msg.ToJson ());
            Assert.IsTrue (JToken.DeepEquals (json, back), $"re-serialized JSON differs:\n{json}\n{back}");
        }
    }
}
