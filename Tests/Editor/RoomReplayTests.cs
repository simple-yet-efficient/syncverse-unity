using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SyncVerse.Tests {
    /// <summary>
    /// The resume replay rules on a whole <see cref="SyncVerseRoom"/>: a fake socket and a fake clock, real frames from the
    /// relay's codecs. No views (they need the engine), so players, the master and tokens carry the cases.
    /// </summary>
    public class RoomReplayTests {
        const ushort A = 1, B = 2, C = 3;
        const ushort WindowMs = 5000;

        sealed class FakeSocket : IRoomSocket {
            public string Url;
            public Action Open, Drop;
            public Action<ArraySegment<byte>> Data;
            public readonly List<byte[]> Sent = new List<byte[]> ();
            public bool Closed;

            public void Send (ArraySegment<byte> frame) {
                var copy = new byte[frame.Count];
                Buffer.BlockCopy (frame.Array, frame.Offset, copy, 0, frame.Count);
                Sent.Add (copy);
            }

            public void Release () { }
            public void Disconnect () => Closed = true;
            public void Feed (ArraySegment<byte> frame) => Data (frame);
        }

        double now = 100;
        readonly List<FakeSocket> sockets = new List<FakeSocket> ();
        readonly List<(ushort id, bool connected)> connectionEvents = new List<(ushort, bool)> ();
        readonly List<ushort> left = new List<ushort> ();
        readonly List<TokenEvent> tokenEvents = new List<TokenEvent> ();
        SyncVerseRoom room;
        LogLevel level;

        FakeSocket Socket => sockets[sockets.Count - 1];

        [SetUp]
        public void SetUp () {
            level = SyncVerseLog.Level;
            SyncVerseLog.Level = LogLevel.None; // Debug.Log needs the engine
            now = 100;
            sockets.Clear ();
            connectionEvents.Clear ();
            left.Clear ();
            tokenEvents.Clear ();
        }

        [TearDown]
        public void TearDown () {
            room?.Disconnect ();
            room = null;
            SyncVerseLog.Level = level;
        }

        /// <summary>We are A; B and C are seated; <paramref name="master"/> is master client.</summary>
        void Joined (ushort master = A) {
            var info = new RoomInfo { Id = "r", Server = "ws://relay.test/rooms/r" };
            room = new SyncVerseRoom (info, new[] { "resume", "token" }, () => now, (url, open, drop, data) => {
                var s = new FakeSocket { Url = url, Open = open, Drop = drop, Data = data };
                sockets.Add (s);
                return s;
            }) { UseDatagrams = false };
            room.OnPlayerConnectionChanged += (p, connected) => connectionEvents.Add ((p.Id, connected));
            room.OnPlayerLeft += (p) => left.Add (p.Id);
            room.OnTokenEvent += (e) => tokenEvents.Add (e);
            Socket.Open ();
            Socket.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            Socket.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            room.Join ("A");
            Socket.Feed (JoinAsPlayerResponse.Encode (A, JoinAsPlayerResponseStatus.Success, master, true, true, new StringDictionary (), new StringDictionary (),
                new JoinExtra (new[] { "resume", "token" }, "cred-1", WindowMs)));
            Assert.IsTrue (room.IsJoined, "joined");
        }

        /// <summary>Our socket drops; the retry socket opens and the relay answers Ok with <paramref name="master"/>.</summary>
        FakeSocket DropAndAnswer (ushort master = A) {
            Socket.Drop ();
            Assert.IsTrue (room.IsResuming, "resuming");
            var s = Socket;
            StringAssert.Contains ("resume=1", s.Url);
            s.Open ();
            s.Feed (ResumeResponse.Encode (A, ResumeStatus.Ok, master, true, true, new StringDictionary (), new StringDictionary (), "cred-2", WindowMs));
            return s;
        }

        static ArraySegment<byte> OwnResumed => PlayerConnectionEvent.Encode (A, PlayerConnectionState.Resumed);

        static ArraySegment<byte> Token (ushort actor, TokenEventKind kind, ushort id, ushort holder, uint deadline) =>
            TokenEvent.Encode (actor, kind, TokenRejectReason.None, id, holder, string.Empty, 0, string.Empty, 1000, deadline);

        void Tick (double seconds) {
            now += seconds;
            room.TickForTests ();
        }

        bool Connected (ushort id) => room.Players[id].IsConnected;

        // ---- overlapping drops (council R2 M5) -----------------------------------------------------

        [Test]
        public void AHolderStillAwayStaysAwayWhenWeResumeFirst () {
            // B drops with 200 ms left on the potato, A (master) freezes B, then A drops and resumes first.
            Joined ();
            Socket.Feed (PlayerConnectionEvent.Encode (B, PlayerConnectionState.Suspended));
            Assert.IsFalse (Connected (B));
            connectionEvents.Clear ();
            Tick (1);
            var s = DropAndAnswer ();
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            s.Feed (OwnResumed);
            Assert.IsFalse (room.IsResuming, "resumed");
            Assert.IsFalse (Connected (B), "the replayed join says nothing about B's socket");
            CollectionAssert.DoesNotContain (connectionEvents, (B, true), "nobody may thaw B yet");
            Tick (2);
            Assert.IsFalse (Connected (B), "still inside B's resume window");
        }

        [Test]
        public void TheHoldersOwnResumedBringsThemBack () {
            Joined ();
            Socket.Feed (PlayerConnectionEvent.Encode (B, PlayerConnectionState.Suspended));
            var s = DropAndAnswer ();
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            s.Feed (OwnResumed);
            s.Feed (PlayerConnectionEvent.Encode (B, PlayerConnectionState.Resumed));
            Assert.IsTrue (Connected (B));
            CollectionAssert.Contains (connectionEvents, (B, true));
        }

        [Test]
        public void LiveTrafficFromTheHolderBringsThemBack () {
            // B's Resumed went out while we were away ourselves: B's own pass proves B is back.
            Joined ();
            Socket.Feed (PlayerConnectionEvent.Encode (B, PlayerConnectionState.Suspended));
            var s = DropAndAnswer ();
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            s.Feed (Token (0, TokenEventKind.State, 1, B, 5000));
            s.Feed (OwnResumed);
            Assert.IsFalse (Connected (B), "a replayed State is not B acting");
            s.Feed (Token (B, TokenEventKind.Pass, 1, C, 6000));
            Assert.IsTrue (Connected (B), "B passed: B is back");
        }

        [Test]
        public void AHolderStillSeatedAfterTheirWindowIsBack () {
            Joined ();
            Socket.Feed (PlayerConnectionEvent.Encode (B, PlayerConnectionState.Suspended));
            double suspended = now;
            var s = DropAndAnswer ();
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            s.Feed (OwnResumed);
            now = suspended + WindowMs / 1000.0 + SyncVerseRoom.SuspendedLeaveSlackSeconds - 0.1;
            room.TickForTests ();
            Assert.IsFalse (Connected (B), "a PlayerLeft may still be on its way");
            Tick (0.1);
            Assert.IsTrue (Connected (B), "the relay keeps nobody seated past the window who has not resumed");
        }

        [Test]
        public void AHolderWhoLeavesIsNeverBroughtBack () {
            Joined ();
            Socket.Feed (PlayerConnectionEvent.Encode (B, PlayerConnectionState.Suspended));
            var s = DropAndAnswer ();
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            s.Feed (OwnResumed);
            s.Feed (PlayerLeftEvent.Encode (B));
            Tick (10);
            Assert.IsFalse (room.Players.ContainsKey (B));
            CollectionAssert.DoesNotContain (connectionEvents, (B, true));
        }

        // ---- master (council R2 Codex minor) ---------------------------------------------------------

        [Test]
        public void ALiveMasterChangeIsNotRolledBackByTheResponsesMaster () {
            Joined (master: B);
            var s = DropAndAnswer (master: B);
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            s.Feed (MasterClientChangedEvent.Encode (C)); // B handed the room to C after the response went out
            s.Feed (OwnResumed);
            Assert.AreEqual (C, room.MasterClient.Id, "C is the newer master");
        }

        [Test]
        public void TheResponsesMasterAppliesWhenNothingNewerCame () {
            Joined (master: B);
            var s = DropAndAnswer (master: C); // C became master while we were away
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (PlayerJoinedEvent.Encode (C, "C", new StringDictionary ()));
            s.Feed (OwnResumed);
            Assert.AreEqual (C, room.MasterClient.Id);
        }

        // ---- the deferred reconcile after a fallback close (council R2 Claude minor 4) ----------------

        FakeSocket ResumeWhereCLeftAndTheFallbackCloses () {
            Joined ();
            Socket.Feed (Token (A, TokenEventKind.Set, 5, C, 9000)); // a token that will be removed while we are away
            var s = DropAndAnswer ();
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ())); // C left during the outage: no replay
            Tick (SyncVerseRoom.ResumeFinishFallbackSeconds + 0.1);
            Assert.IsFalse (room.IsResuming, "the idle fallback finished the resume");
            Assert.IsTrue (room.Players.ContainsKey (C), "a fallback close prunes nothing yet");
            Assert.IsTrue (room.Tokens.ContainsKey (5));
            return s;
        }

        [Test]
        public void OurLateResumedReconcilesTheSnapshot () {
            var s = ResumeWhereCLeftAndTheFallbackCloses ();
            s.Feed (Token (A, TokenEventKind.Set, 7, B, 12000)); // live while trailing
            s.Feed (OwnResumed);
            Assert.IsFalse (room.Players.ContainsKey (C), "the late marker proves the snapshot complete: C is gone");
            CollectionAssert.Contains (left, C);
            Assert.IsFalse (room.Tokens.ContainsKey (5), "token 5 had no State in the snapshot");
            Assert.IsTrue (room.Tokens.ContainsKey (7), "a token set live after the fallback survives");
            Assert.IsTrue (room.Players.ContainsKey (B));
        }

        [Test]
        public void TheTrailingWindowEndingReconcilesTheSnapshot () {
            var s = ResumeWhereCLeftAndTheFallbackCloses ();
            s.Feed (PlayerJoinedEvent.Encode (4, "D", new StringDictionary ())); // joined live after the fallback
            Tick (ResumeSnapshot.TrailingSeconds - 0.5);
            Assert.IsTrue (room.Players.ContainsKey (C), "still trailing");
            Tick (0.6);
            Assert.IsFalse (room.Players.ContainsKey (C), "reconciled when the trailing window ended");
            Assert.IsTrue (room.Players.ContainsKey (4), "a live join survives");
            Assert.IsFalse (room.Tokens.ContainsKey (5));
            Assert.That (tokenEvents.Exists (e => e.Kind == TokenEventKind.Removed && e.TokenId == 5), "the game hears the token went");
        }

        [Test]
        public void ACompleteSnapshotStillPrunesAtOnce () {
            Joined ();
            var s = DropAndAnswer ();
            s.Feed (PlayerJoinedEvent.Encode (B, "B", new StringDictionary ()));
            s.Feed (OwnResumed);
            Assert.IsFalse (room.Players.ContainsKey (C));
            Tick (ResumeSnapshot.TrailingSeconds + 1);
            Assert.AreEqual (1, left.Count, "pruned once");
        }
    }
}
