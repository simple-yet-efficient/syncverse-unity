using System;

namespace SyncVerse {
    /// <summary>Who receives an RPC. Buffered variants are replayed to players who join later.</summary>
    public enum RpcTarget {
        /// <summary>Everyone, executed locally right away.</summary>
        All,
        Others,
        /// <summary>The master client (executed locally if that is you).</summary>
        MasterClient,
        /// <summary>Everyone now and every future joiner; executed locally right away.</summary>
        AllBuffered,
        OthersBuffered,
        /// <summary>Like AllBuffered but only the latest call per (view, method) is kept for late joiners.</summary>
        AllBufferedLast,
        OthersBufferedLast,
        /// <summary>Everyone including you, but only when the server echoes it back (same order for all).</summary>
        AllViaServer,
    }

    /// <summary>Marks a method as callable through <see cref="SyncVerseView.RPC(string, RpcTarget, object[])"/>.</summary>
    [AttributeUsage (AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class SyncRPCAttribute : Attribute { }

    /// <summary>Who sent an RPC or state update, and on which view. Optional trailing parameter of RPC methods.</summary>
    public readonly struct SyncVerseMessageInfo {
        /// <summary>May be null if the sender already left.</summary>
        public readonly Player Sender;
        public readonly SyncVerseView View;
        /// <summary>Local <c>Time.time</c> when the message was handled.</summary>
        public readonly float Timestamp;

        public SyncVerseMessageInfo (Player sender, SyncVerseView view, float timestamp) {
            Sender = sender;
            View = view;
            Timestamp = timestamp;
        }

        public override string ToString () {
            return $"from {Sender?.ToString () ?? "?"} on view {View?.ViewId}";
        }
    }

    /// <summary>
    /// Implement on any component of a networked prefab to sync state. Called at the view's send rate on the
    /// owner (stream.IsWriting) and on every receive elsewhere (stream.IsReading). Keep the same order of
    /// reads and writes; use <c>stream.Serialize(ref x)</c> to write it once.
    /// </summary>
    public interface ISyncVerseObservable {
        void OnSerializeView (SyncVerseStream stream, SyncVerseMessageInfo info);
    }
}
