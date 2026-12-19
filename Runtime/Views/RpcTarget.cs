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

    /// <summary>How one RPC travels. Pick per call: <c>view.RPC ("Aim", RpcTarget.Others, Delivery.Fast, dir)</c>.</summary>
    public enum Delivery : byte {
        /// <summary>Always arrives, in order with every other reliable message (the WebSocket). For events that must happen.</summary>
        Reliable = 0,
        /// <summary>
        /// Like UDP: unordered and unreliable, so a lost or late message never holds up later ones. Goes over the datagram
        /// side channel (WebRTC <c>ordered=false, maxRetransmits=0</c> / WebTransport datagrams) when it is up, else the
        /// WebSocket, where the server drops it for a lagging receiver instead of queueing it. Never buffered. For data a
        /// newer message supersedes (inputs, aim, cosmetic hits, voice activity). Needs server 0.6.0+ (Welcome feature
        /// "unreliableRpc"); against older servers it is sent <see cref="Reliable"/>.
        /// </summary>
        Fast = 1,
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
