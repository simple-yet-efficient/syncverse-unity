using NUnit.Framework;

namespace SyncVerse.Tests {
    public class ResumeTests {
        const float At = 100f;
        static readonly float Fallback = SyncVerseRoom.ResumeFinishFallbackSeconds;

        static ResumeSnapshot Begun (params uint[] viewsBefore) {
            var s = new ResumeSnapshot ();
            s.Begin (At, viewsBefore);
            return s;
        }

        [Test]
        public void TheSnapshotClosesItselfAfterTwoIdleSeconds () {
            var s = Begun ();
            Assert.IsFalse (s.IdleOverdue (At), "just answered");
            Assert.IsFalse (s.IdleOverdue (At + 1.9f), "Resumed may still be on its way");
            Assert.IsTrue (s.IdleOverdue (At + Fallback), "bounded");
        }

        [Test]
        public void ASnapshotStillArrivingStaysOpen () {
            var s = Begun ();
            // A long snapshot: a frame every second for 10 s. Age alone would have closed it at 2 s.
            for (int i = 1; i <= 10; i++) {
                s.Frame (At + i);
                Assert.IsFalse (s.IdleOverdue (At + i + 1.5f), $"frame at +{i} s keeps it open");
            }
            Assert.IsTrue (s.IdleOverdue (At + 10 + Fallback), "idle after the last frame");
        }

        [Test]
        public void LiveTrafficCannotHoldItOpenForever () {
            // The snapshot is in; our Resumed event never comes, and view states arrive every 50 ms.
            var s = Begun ();
            float t = At;
            while (t < At + ResumeSnapshot.MaxOpenSeconds - 0.1f) {
                t += 0.05f;
                s.Frame (t);
                Assert.IsFalse (s.FallbackDue (t), $"open at +{t - At:0.00} s");
            }
            s.Frame (At + ResumeSnapshot.MaxOpenSeconds);
            Assert.IsFalse (s.IdleOverdue (At + ResumeSnapshot.MaxOpenSeconds), "never idle");
            Assert.IsTrue (s.FallbackDue (At + ResumeSnapshot.MaxOpenSeconds), "bounded by age");
            s.CloseByFallback (At + ResumeSnapshot.MaxOpenSeconds);
            Assert.AreEqual (ResumeSnapshot.Close.Late, s.OwnResumed (), "a Resumed after it prunes nothing");
        }

        [Test]
        public void NoFallbackWithoutASnapshot () {
            var s = new ResumeSnapshot ();
            Assert.IsFalse (s.IdleOverdue (200f), "before the ResumeResponse");
            s.Begin (At, new uint[0]);
            Assert.AreEqual (ResumeSnapshot.Close.Complete, s.OwnResumed ());
            Assert.IsFalse (s.IdleOverdue (At + 30f), "after the Resumed event closed it");
        }

        [Test]
        public void ACompleteCloseNamesWhatTheSnapshotNoLongerHas () {
            var s = Begun (10, 11, 12);
            s.SeenPlayers.Add (2);
            s.SeenViews.Add (10);
            s.SeenViews.Add (12);
            s.SeenTokens.Add (1);
            Assert.AreEqual (ResumeSnapshot.Close.Complete, s.OwnResumed ());
            CollectionAssert.AreEquivalent (new ushort[] { 3 }, s.PlayersToPrune (new ushort[] { 1, 2, 3 }, 1), "never us");
            CollectionAssert.AreEquivalent (new uint[] { 11 }, s.ViewsToPrune ());
            CollectionAssert.AreEquivalent (new ushort[] { 2 }, s.TokensToPrune (new ushort[] { 1, 2 }), "removed while away");
        }

        [Test]
        public void ALateResumedAfterTheFallbackIsANoOp () {
            var s = Begun (10);
            Assert.IsTrue (s.IdleOverdue (At + Fallback));
            s.CloseByFallback (At + Fallback);
            Assert.IsFalse (s.Open);
            Assert.IsTrue (s.Filtering, "trailing snapshot frames are still deduped");
            // Trailing snapshot frames land; nothing was pruned by the fallback.
            s.SeenViews.Add (10);
            Assert.AreEqual (ResumeSnapshot.Close.Late, s.OwnResumed (), "late: no second finish, no prune, no OnResumed");
            Assert.IsFalse (s.Filtering);
            Assert.AreEqual (ResumeSnapshot.Close.Unexpected, s.OwnResumed (), "a second one is unexpected and logged");
        }

        [Test]
        public void TrailingFilteringIsBounded () {
            var s = Begun ();
            s.CloseByFallback (At);
            s.EndTrailingIfDue (At + ResumeSnapshot.TrailingSeconds - 0.1f);
            Assert.IsTrue (s.Filtering);
            s.EndTrailingIfDue (At + ResumeSnapshot.TrailingSeconds);
            Assert.IsFalse (s.Filtering);
            Assert.AreEqual (ResumeSnapshot.Close.Unexpected, s.OwnResumed ());
        }

        [Test]
        public void TheTrailingEndSaysSoOnce () {
            var s = Begun ();
            s.CloseByFallback (At);
            Assert.IsFalse (s.EndTrailingIfDue (At + 1f));
            Assert.IsTrue (s.EndTrailingIfDue (At + ResumeSnapshot.TrailingSeconds), "time for the deferred reconcile");
            Assert.IsFalse (s.EndTrailingIfDue (At + ResumeSnapshot.TrailingSeconds + 1f), "only once");
        }

        [Test]
        public void BufferedRpcsOnOldViewsAreDroppedOnlyWhileTheSnapshotIsOpen () {
            var s = Begun (10);
            Assert.IsTrue (s.DropsReplayedRpc (10, true), "a replay of one we already ran");
            Assert.IsFalse (s.DropsReplayedRpc (10, false), "unbuffered is live");
            Assert.IsFalse (s.DropsReplayedRpc (11, true), "a view new to us: run its log");
            s.CloseByFallback (At + Fallback);
            Assert.IsTrue (s.Filtering);
            Assert.IsFalse (s.DropsReplayedRpc (10, true), "after the fallback the snapshot is in; what trails is live");
        }

        [Test]
        public void AMasterChangeCountsOnlyAfterTheResponse () {
            var s = new ResumeSnapshot ();
            s.MasterChanged ();
            Assert.IsFalse (s.MasterChangedLive, "no snapshot open: nothing to protect");
            s.Begin (At, new uint[0]);
            Assert.IsFalse (s.MasterChangedLive, "Begin clears it");
            s.MasterChanged ();
            Assert.IsTrue (s.MasterChangedLive);
            s.Reset ();
            Assert.IsFalse (s.MasterChangedLive);
        }

        [Test]
        public void AResumedWithNoResumeInProgressIsUnexpected () {
            Assert.AreEqual (ResumeSnapshot.Close.Unexpected, new ResumeSnapshot ().OwnResumed ());
        }

        [Test]
        public void ADropMidSnapshotForgetsIt () {
            // The resumed socket drops (or the app disconnects between retries): the next attempt starts clean.
            var s = Begun (10);
            s.SeenPlayers.Add (2);
            s.Reset ();
            Assert.IsFalse (s.Open);
            Assert.IsFalse (s.Filtering);
            Assert.IsFalse (s.IdleOverdue (At + 30f));
            Assert.AreEqual (0, s.ViewsToPrune ().Count);
            Assert.AreEqual (ResumeSnapshot.Close.Unexpected, s.OwnResumed ());
        }

        [Test]
        public void DisconnectBetweenRetriesEndsTheResume () {
            // Joined, the socket dropped and the next attempt is not due yet: no socket, still resuming. Disconnect() used
            // to return there and leave IsResuming set (the retry then came back).
            Assert.AreEqual (SyncVerseRoom.DisconnectAction.EndResume, SyncVerseRoom.DisconnectStep (hasSocket: false, isResuming: true));
            Assert.AreEqual (SyncVerseRoom.DisconnectAction.CloseSocket, SyncVerseRoom.DisconnectStep (true, true));
            Assert.AreEqual (SyncVerseRoom.DisconnectAction.CloseSocket, SyncVerseRoom.DisconnectStep (true, false));
            Assert.AreEqual (SyncVerseRoom.DisconnectAction.Nothing, SyncVerseRoom.DisconnectStep (false, false));
        }
    }
}
