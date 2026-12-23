using System.Collections.Generic;

namespace SyncVerse {
    /// <summary>
    /// Bookkeeping for the snapshot a resumed socket replays (CONTRACT §2.14): what arrived, and when it is safe to close.
    /// Pure (time comes in as an argument) so the ordering rules are testable without a socket.
    /// <para>
    /// The server sends the snapshot right after the <see cref="ResumeResponse"/> and closes it with our own Resumed
    /// event. Only that event proves the snapshot is complete, so only it prunes what the snapshot no longer has.
    /// If it never comes, the snapshot is closed after <see cref="SyncVerseRoom.ResumeFinishFallbackSeconds"/> with
    /// no snapshot frame at all (idle, not age), and nothing is pruned: what is still on its way must survive.
    /// Until the late Resumed event, the next drop or <see cref="TrailingSeconds"/> the dedupe filters stay on, so late
    /// snapshot frames are absorbed instead of being applied twice.
    /// </para>
    /// </summary>
    internal sealed class ResumeSnapshot {
        public enum Close {
            /// <summary>Our Resumed event closed an open snapshot: complete, prune and flush.</summary>
            Complete,
            /// <summary>Our Resumed event after the fallback already closed it: nothing to do but stop filtering.</summary>
            Late,
            /// <summary>Our Resumed event with no resume in progress.</summary>
            Unexpected,
        }

        /// <summary>The ResumeResponse came and our Resumed event has not (and no fallback yet).</summary>
        public bool Open { get; private set; }
        /// <summary>The fallback closed it; snapshot frames may still trail in.</summary>
        public bool Trailing { get; private set; }
        /// <summary>Snapshot frames are deduped against what we already had (Open or Trailing).</summary>
        public bool Filtering => Open || Trailing;
        public float LastFrameAt { get; private set; }
        /// <summary>When the ResumeResponse opened it.</summary>
        public float OpenedAt { get; private set; }
        float trailEndsAt;

        /// <summary>
        /// The most an open snapshot waits for our Resumed event (s). The server sends the whole snapshot in one write right
        /// after the ResumeResponse, so it is in long before this; but once it is in, live traffic (view states, other
        /// players' events) keeps arriving and would hold an idle-only close open for good, with our sends queued
        /// (twoBombs, 23 Dec: the victim never heard its Resumed and stayed resuming; the master took them for away).
        /// </summary>
        public const float MaxOpenSeconds = 6f;

        /// <summary>How long after a fallback close trailing snapshot frames are still deduped.</summary>
        public const float TrailingSeconds = 5f;

        public readonly HashSet<ushort> SeenPlayers = new HashSet<ushort> ();
        public readonly HashSet<uint> SeenViews = new HashSet<uint> ();
        public readonly HashSet<uint> ViewsBefore = new HashSet<uint> ();
        public readonly HashSet<ushort> SeenTokens = new HashSet<ushort> ();

        /// <summary>A MasterClientChanged came after the ResumeResponse: it is newer than the response's master.</summary>
        public bool MasterChangedLive { get; private set; }

        /// <summary>A MasterClientChanged arrived on this socket.</summary>
        public void MasterChanged () {
            if (Open || Trailing) MasterChangedLive = true;
        }

        /// <summary>
        /// A buffered RPC for a view we had before the drop, while the snapshot is open: a replay of one we already ran.
        /// After a fallback close the snapshot (one write, right after the response) is in, so what trails is live.
        /// </summary>
        public bool DropsReplayedRpc (uint viewId, bool isBuffered) => Open && isBuffered && ViewsBefore.Contains (viewId);

        /// <summary>The ResumeResponse arrived (Ok). <paramref name="viewsBefore"/>: view ids we had before the drop.</summary>
        public void Begin (float now, IEnumerable<uint> viewsBefore) {
            Open = true;
            Trailing = false;
            MasterChangedLive = false;
            LastFrameAt = now;
            OpenedAt = now;
            SeenPlayers.Clear ();
            SeenViews.Clear ();
            SeenTokens.Clear ();
            ViewsBefore.Clear ();
            foreach (var id in viewsBefore) ViewsBefore.Add (id);
        }

        /// <summary>Any frame on the resumed socket while the snapshot is open keeps it alive.</summary>
        public void Frame (float now) {
            if (Open) LastFrameAt = now;
        }

        /// <summary>No snapshot frame for <see cref="SyncVerseRoom.ResumeFinishFallbackSeconds"/>: close it without pruning.</summary>
        public bool IdleOverdue (float now) => Open && now - LastFrameAt >= SyncVerseRoom.ResumeFinishFallbackSeconds;

        /// <summary>Open for <see cref="MaxOpenSeconds"/> without our Resumed event, however busy the socket is.</summary>
        public bool AgeOverdue (float now) => Open && now - OpenedAt >= MaxOpenSeconds;

        /// <summary>Close it by the fallback now (no prune): idle, or open too long.</summary>
        public bool FallbackDue (float now) => IdleOverdue (now) || AgeOverdue (now);

        public void CloseByFallback (float now) {
            Open = false;
            Trailing = true;
            trailEndsAt = now + TrailingSeconds;
        }

        /// <summary>True when this call ended the trailing window (no late Resumed came): time for the deferred reconcile.</summary>
        public bool EndTrailingIfDue (float now) {
            if (!Trailing || now < trailEndsAt) return false;
            Trailing = false;
            return true;
        }

        public Close OwnResumed () {
            if (Open) {
                Open = false;
                Trailing = false;
                return Close.Complete;
            }
            if (Trailing) {
                Trailing = false;
                return Close.Late;
            }
            return Close.Unexpected;
        }

        /// <summary>A socket dropped or the room was torn down: nothing of this snapshot carries over.</summary>
        public void Reset () {
            Open = false;
            Trailing = false;
            MasterChangedLive = false;
            SeenPlayers.Clear ();
            SeenViews.Clear ();
            SeenTokens.Clear ();
            ViewsBefore.Clear ();
        }

        /// <summary>Players to drop at a complete close: known before, not in the snapshot, not us.</summary>
        public List<ushort> PlayersToPrune (IEnumerable<ushort> known, ushort localId) {
            var drop = new List<ushort> ();
            foreach (var id in known) if (id != localId && !SeenPlayers.Contains (id)) drop.Add (id);
            return drop;
        }

        /// <summary>Views to drop at a complete close: had before the drop, not replayed.</summary>
        public List<uint> ViewsToPrune () {
            var drop = new List<uint> ();
            foreach (var id in ViewsBefore) if (!SeenViews.Contains (id)) drop.Add (id);
            return drop;
        }

        /// <summary>Tokens to drop at a complete close: known locally, no State in the snapshot (removed while we were away).</summary>
        public List<ushort> TokensToPrune (IEnumerable<ushort> known) {
            var drop = new List<ushort> ();
            foreach (var id in known) if (!SeenTokens.Contains (id)) drop.Add (id);
            return drop;
        }
    }
}
