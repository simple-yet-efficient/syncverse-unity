using System;
using NUnit.Framework;

namespace SyncVerse.Tests {
    /// <summary>Protocol 2 / cloud connect: master message parsing, URL building, enum values from CONTRACT.md.</summary>
    public class CloudTests {
        [Test]
        public void TypeFortyNineIsNoLongerAMasterMessage () {
            // ConnectRejected (0x31) was removed: refusals are HTTP errors before the upgrade.
            Assert.IsNull (MasterMessage.Parse ("{\"type\":49,\"code\":4,\"message\":\"x\"}"));
        }

        [Test]
        public void BuildsCheckUrls () {
            Assert.AreEqual ("http://localhost:9000/master/check?appId=a&protocol=2",
                ConnectDiagnostics.CheckUrl ("ws://localhost:9000/master?appId=a&protocol=2"));
            Assert.AreEqual ("https://connect.example.com/master/check?appId=sv_app_x&token=a.b%2Bc&protocol=2",
                ConnectDiagnostics.CheckUrl ("wss://connect.example.com/master?appId=sv_app_x&token=a.b%2Bc&protocol=2"));
            Assert.AreEqual ("https://s1.example.com:8443/rooms/room-abc/check?ticket=eyJ2.c2ln%2B%2F%3D",
                ConnectDiagnostics.CheckUrl (RoomInfo.BuildConnectUrl ("wss://s1.example.com:8443/rooms/room-abc", "eyJ2.c2ln+/=")));
            Assert.AreEqual ("http://h/rooms/r/check", ConnectDiagnostics.CheckUrl ("ws://h/rooms/r"));
            Assert.IsNull (ConnectDiagnostics.CheckUrl ("not a url"));
            Assert.IsNull (ConnectDiagnostics.CheckUrl ("ftp://h/x"));
        }

        [Test]
        public void ParsesCheckResults () {
            var ok = ConnectDiagnostics.Parse ("{\"ok\":true,\"code\":0,\"message\":\"ok\"}", 200);
            Assert.IsTrue (ok.Ok);
            Assert.IsFalse (ok.IsRefusal);

            var quota = ConnectDiagnostics.Parse ("{\"ok\":false,\"code\":4,\"message\":\"Project connection limit (CCU) reached\"}", 429);
            Assert.IsTrue (quota.IsRefusal);
            Assert.AreEqual (ConnectErrorCode.QuotaExceeded, quota.Code);
            Assert.AreEqual (429, quota.HttpStatus);
            Assert.AreEqual ("Project connection limit (CCU) reached", quota.Message);

            var ticket = ConnectDiagnostics.Parse ("{\"ok\":false,\"code\":10,\"message\":\"Missing, expired or invalid room ticket\"}", 401);
            Assert.AreEqual (ConnectErrorCode.InvalidTicket, ticket.Code);

            var garbage = ConnectDiagnostics.Parse ("<html>502 Bad Gateway</html>", 502);
            Assert.IsFalse (garbage.Ok);
            Assert.IsFalse (garbage.IsRefusal);
            StringAssert.Contains ("502", garbage.Message);

            var none = ConnectDiagnostics.Parse (null, 0);
            Assert.IsFalse (none.IsRefusal);
            Assert.AreEqual ("server unreachable", none.Message);
        }

        [Test]
        public void ParsesWelcomeWithAndWithoutRegion () {
            var cloud = (WelcomeMessage) MasterMessage.Parse ("{\"type\":48,\"protocol\":2,\"serverVersion\":\"0.2.0\",\"region\":\"eu\"}");
            Assert.AreEqual (2, cloud.Protocol);
            Assert.AreEqual ("eu", cloud.Region);
            var self = (WelcomeMessage) MasterMessage.Parse ("{\"type\":48,\"protocol\":2,\"serverVersion\":\"0.2.0\"}");
            Assert.IsNull (self.Region);
        }

        [Test]
        public void ParsesRoomInfoWithTicket () {
            string json = "{\"type\":17,\"reqId\":7,\"status\":0,\"room\":{\"id\":\"room-abc\",\"name\":\"r\",\"players\":0,\"maxPlayers\":8," +
                "\"server\":\"wss://s1.example.com/rooms/room-abc\",\"isVisible\":true,\"isOpen\":true,\"publicProps\":{}," +
                "\"region\":\"eu\",\"ticket\":\"eyJ2IjoxfQ.c2ln+/=\"}}";
            var res = (CreateRoomResponse) MasterMessage.Parse (json);
            Assert.IsTrue (res.Success);
            Assert.AreEqual ("eu", res.Room.Region);
            Assert.AreEqual ("eyJ2IjoxfQ.c2ln+/=", res.Room.Ticket);
            Assert.AreEqual ("wss://s1.example.com/rooms/room-abc?ticket=eyJ2IjoxfQ.c2ln%2B%2F%3D", res.Room.ConnectUrl);
        }

        [Test]
        public void ParsesNewStatuses () {
            Assert.AreEqual (CreateRoomResponseStatus.RoomLimit, ((CreateRoomResponse) MasterMessage.Parse ("{\"type\":17,\"status\":6}")).Status);
            Assert.AreEqual (CreateRoomResponseStatus.NotAllowed, ((CreateRoomResponse) MasterMessage.Parse ("{\"type\":17,\"status\":7}")).Status);
            Assert.AreEqual (GetRoomDataResponseStatus.NotAllowed, ((GetRoomDataResponse) MasterMessage.Parse ("{\"type\":18,\"status\":2}")).Status);
            Assert.AreEqual (JoinRandomRoomResponseStatus.NotAllowed, ((JoinRandomRoomResponse) MasterMessage.Parse ("{\"type\":22,\"status\":2}")).Status);
        }

        [Test]
        public void CopyFromKeepsTicketUnlessNewOneArrives () {
            var info = new RoomInfo { Id = "r", Server = "ws://x/rooms/r", Ticket = "t1" };
            info.CopyFrom (new RoomInfo { Id = "r", Server = "ws://x/rooms/r", PlayerCount = 3 });
            Assert.AreEqual ("t1", info.Ticket);
            Assert.AreEqual (3, info.PlayerCount);
            info.CopyFrom (new RoomInfo { Id = "r", Server = "ws://x/rooms/r", Ticket = "t2" });
            Assert.AreEqual ("t2", info.Ticket);
        }

        [Test]
        public void RoomUrlWithoutTicketIsUnchanged () {
            Assert.AreEqual ("ws://localhost:9000/rooms/room-1", RoomInfo.BuildConnectUrl ("ws://localhost:9000/rooms/room-1", null));
            Assert.AreEqual ("ws://h/rooms/r?a=1&ticket=x", RoomInfo.BuildConnectUrl ("ws://h/rooms/r?a=1", "x"));
        }

        [Test]
        public void BuildsSelfHostedMasterUrl () {
            Assert.AreEqual ("ws://localhost:9000/master?protocol=2", SyncVerseMaster.BuildMasterUrl ("localhost:9000", null, null, null));
            Assert.AreEqual ("wss://game.example.com/master?protocol=2", SyncVerseMaster.BuildMasterUrl ("wss://game.example.com/whatever?x=1", null, null, "auto"));
        }

        [Test]
        public void BuildsCloudMasterUrlWithEscaping () {
            string url = SyncVerseMaster.BuildMasterUrl ("wss://connect.example.com", "sv_app_abc123", "a.b+c/d=", "us east");
            Assert.AreEqual ("wss://connect.example.com/master?appId=sv_app_abc123&token=a.b%2Bc%2Fd%3D&region=us%20east&protocol=2", url);
            var uri = new Uri (url);
            Assert.AreEqual ("/master", uri.AbsolutePath);
        }

        [Test]
        public void RedactsTokenForLogs () {
            Assert.AreEqual ("wss://c/master?appId=a&token=***&protocol=2", SyncVerseMaster.RedactToken ("wss://c/master?appId=a&token=secret&protocol=2"));
            Assert.AreEqual ("wss://c/master?token=***", SyncVerseMaster.RedactToken ("wss://c/master?token=secret"));
            Assert.AreEqual ("ws://h/master?protocol=2", SyncVerseMaster.RedactToken ("ws://h/master?protocol=2"));
        }

        [Test]
        public void ValidatesAppIds () {
            Assert.IsTrue (SyncVerseSettings.IsValidAppId ("sv_app_abcdefghij0123456789"));
            Assert.IsFalse (SyncVerseSettings.IsValidAppId ("sv_app_"));
            Assert.IsFalse (SyncVerseSettings.IsValidAppId ("sv_key_abc"));
            Assert.IsFalse (SyncVerseSettings.IsValidAppId (null));
        }

        [Test]
        public void EnumValuesMatchContract () {
            Assert.AreEqual (2, Protocol.Version);
            Assert.AreEqual (4002, Protocol.CloseKicked);
            Assert.AreEqual (4008, Protocol.CloseIdle);
            Assert.AreEqual (4009, Protocol.CloseKickedByMaster);
            Assert.AreEqual (0x0b, (int) RoomMessageType.KickPlayer);
            Assert.AreEqual (0x0c, (int) RoomMessageType.SetMasterClient);
            Assert.AreEqual (0x2b, (int) RoomMessageType.KickedEvent);
            Assert.AreEqual (5, (int) JoinAsPlayerResponseStatus.Kicked);
            int[] connect = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
            ConnectErrorCode[] connectNames = {
                ConnectErrorCode.Unknown, ConnectErrorCode.InvalidAppId, ConnectErrorCode.TokenRequired, ConnectErrorCode.InvalidToken,
                ConnectErrorCode.QuotaExceeded, ConnectErrorCode.OriginNotAllowed, ConnectErrorCode.ProjectPaused,
                ConnectErrorCode.RateLimited, ConnectErrorCode.ProtocolMismatch, ConnectErrorCode.ServiceUnavailable,
                ConnectErrorCode.InvalidTicket, ConnectErrorCode.RoomNotFound,
            };
            for (int i = 0; i < connect.Length; i++) Assert.AreEqual (connect[i], (int) connectNames[i], connectNames[i].ToString ());
            Assert.IsFalse (Enum.IsDefined (typeof (RoomErrorCode), (ushort) 10), "RoomErrorCode 10 is reserved");
            Assert.IsFalse (Enum.IsDefined (typeof (RoomErrorCode), (ushort) 11), "RoomErrorCode 11 is reserved");
            Assert.AreEqual (12, (int) RoomErrorCode.RateLimited);
            Assert.AreEqual (13, (int) RoomErrorCode.Kicked);
            Assert.AreEqual (6, (int) CreateRoomResponseStatus.RoomLimit);
            Assert.AreEqual (7, (int) CreateRoomResponseStatus.NotAllowed);
        }

        [Test]
        public void ConnectErrorDescribesEveryCode () {
            foreach (ConnectErrorCode code in Enum.GetValues (typeof (ConnectErrorCode))) {
                Assert.IsFalse (string.IsNullOrEmpty (ConnectError.Describe (code)));
            }
            Assert.AreEqual ("InvalidAppId: nope", new ConnectError (ConnectErrorCode.InvalidAppId, "nope").ToString ());
        }
    }
}
