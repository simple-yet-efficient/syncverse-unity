using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SyncVerse.Tests {
    /// <summary>The datagram side-channel state machine (port of syncverse-js bindDatagrams) against a fake connector and clock.</summary>
    public class DatagramLinkTests {
        sealed class FakeChannel : IDatagramChannel {
            public SyncVerseTransport Kind { get; set; }
            public readonly List<byte[]> Sent = new List<byte[]> ();
            public bool Closed;
            public bool Full;
            public int DroppedCount;
            public int Dropped => DroppedCount;
            public Action OnOpen { get; set; }
            public Action<string> OnFail { get; set; }
            public Action<ArraySegment<byte>> OnFrame { get; set; }
            public Action OnClose { get; set; }

            public bool Send (ArraySegment<byte> frame) {
                if (Closed) return false;
                if (Full) { DroppedCount++; return true; }
                var copy = new byte[frame.Count];
                Array.Copy (frame.Array, frame.Offset, copy, 0, frame.Count);
                Sent.Add (copy);
                return true;
            }

            public void Close () { Closed = true; }
        }

        sealed class FakeConnector : IDatagramConnector {
            public DatagramTransport Supported { get; set; } = DatagramTransport.WebTransport | DatagramTransport.WebRtc;
            public readonly List<(SyncVerseTransport kind, DatagramBind bind, FakeChannel ch)> Opened = new List<(SyncVerseTransport, DatagramBind, FakeChannel)> ();
            public FakeChannel Last => Opened[Opened.Count - 1].ch;

            public IDatagramChannel Open (SyncVerseTransport kind, DatagramBind bind, int timeoutMs) {
                var ch = new FakeChannel { Kind = kind };
                Opened.Add ((kind, bind, ch));
                return ch;
            }

            public void Pump () { }
        }

        FakeConnector connector;
        List<uint> binds;
        double now;
        DatagramLink link;
        List<string> changes;
        List<byte[]> received;

        [SetUp]
        public void SetUp () {
            connector = new FakeConnector ();
            binds = new List<uint> ();
            now = 100;
            changes = new List<string> ();
            received = new List<byte[]> ();
            link = new DatagramLink (connector, "ws://host:9000/rooms/r1", binds.Add, () => now);
            link.OnTransportChanged += (t, why) => changes.Add ($"{t}:{why}");
            link.OnFrame += (f) => {
                var copy = new byte[f.Count];
                Array.Copy (f.Array, f.Offset, copy, 0, f.Count);
                received.Add (copy);
            };
        }

        static DatagramBindResponse Ok (uint id, DatagramTransport transports, string url = "https://host:9443/wt?bind=t", ushort max = 1100, string token = "t") {
            return new DatagramBindResponse (0, id, DatagramBindStatus.Ok, url, token, max, "3q2+7w==", transports);
        }

        static ArraySegment<byte> Unreliable (int size) {
            var b = new byte[size];
            b[0] = (byte) RoomMessageType.Unreliable;
            return new ArraySegment<byte> (b);
        }

        void Tick (double seconds) {
            now += seconds;
            link.Tick ();
        }

        [Test]
        public void NoSupportedTransportSkipsTheBind () {
            connector.Supported = DatagramTransport.None;
            link.Start ();
            Assert.IsEmpty (binds);
            Assert.AreEqual (SyncVerseTransport.WebSocket, link.Transport);
            Assert.AreEqual ("unavailable on this platform", link.Reason);
            Assert.IsFalse (link.TrySend (Unreliable (20)));
        }

        [Test]
        public void PrefersWebRtcAndPassesTheBind () {
            link.Start ();
            Assert.AreEqual (1, binds.Count);
            Assert.IsTrue (link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebTransport | DatagramTransport.WebRtc, token: "tok")));
            var (kind, bind, ch) = connector.Opened[0];
            Assert.AreEqual (SyncVerseTransport.WebRtc, kind);
            Assert.AreEqual ("tok", bind.Token);
            Assert.AreEqual ("ws://host:9000/rooms/r1", bind.RoomUrl);
            Assert.AreEqual ("3q2+7w==", bind.CertHash);
            Assert.AreEqual (SyncVerseTransport.WebSocket, link.Transport, "not up until it opens");
            ch.OnOpen ();
            Assert.AreEqual (SyncVerseTransport.WebRtc, link.Transport);
            CollectionAssert.AreEqual (new[] { "WebRtc:bound" }, changes);
        }

        [Test]
        public void WebTransportOnlyWhenAdvertisedWithAUrl () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebTransport, url: ""));
            Assert.IsEmpty (connector.Opened);
            Assert.AreEqual (SyncVerseTransport.WebSocket, link.Transport);
            Assert.AreEqual ("no common transport", link.Reason);
        }

        [Test]
        public void SkipsTransportsTheRuntimeLacks () {
            connector.Supported = DatagramTransport.WebTransport;
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebTransport | DatagramTransport.WebRtc));
            Assert.AreEqual (SyncVerseTransport.WebTransport, connector.Opened[0].kind);
        }

        [Test]
        public void WebRtcFailureFallsBackToWebTransportWithAFreshBind () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebTransport | DatagramTransport.WebRtc, token: "first"));
            connector.Last.OnFail ("rtc signalling 409");
            Assert.AreEqual (2, binds.Count, "the failed attempt may have spent the token");
            Assert.AreNotEqual (binds[0], binds[1]);
            link.HandleBindResponse (Ok (binds[1], DatagramTransport.WebTransport | DatagramTransport.WebRtc, token: "second"));
            Assert.AreEqual (SyncVerseTransport.WebTransport, connector.Opened[1].kind);
            Assert.AreEqual ("second", connector.Opened[1].bind.Token);
            connector.Last.OnOpen ();
            Assert.AreEqual (SyncVerseTransport.WebTransport, link.Transport);
        }

        [Test]
        public void AFailedFirstBindIsRetriedOnceAfterTwoSeconds () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc));
            connector.Last.OnFail ("timeout");
            Assert.AreEqual (1, binds.Count);
            Assert.AreEqual ("timeout", link.Reason);
            Tick (1.9);
            Assert.AreEqual (1, binds.Count, "not before the delay");
            Tick (0.2);
            Assert.AreEqual (2, binds.Count, "one retry with a fresh bind");
            link.HandleBindResponse (Ok (binds[1], DatagramTransport.WebRtc));
            Assert.AreEqual (SyncVerseTransport.WebRtc, connector.Opened[1].kind, "WebRTC first again");
            connector.Last.OnFail ("timeout");
            Tick (60);
            Assert.AreEqual (2, binds.Count, "only once");
            Assert.AreEqual (SyncVerseTransport.WebSocket, link.Transport);
        }

        [Test]
        public void TheFirstBindRetryCanSucceed () {
            link.Start ();
            Tick (1.6);
            Assert.AreEqual ("no answer", link.Reason);
            Tick (2.1);
            Assert.AreEqual (2, binds.Count);
            link.HandleBindResponse (Ok (binds[1], DatagramTransport.WebTransport | DatagramTransport.WebRtc));
            connector.Last.OnOpen ();
            Assert.AreEqual (SyncVerseTransport.WebRtc, link.Transport);
            CollectionAssert.AreEqual (new[] { "WebSocket:no answer", "WebRtc:bound" }, changes);
        }

        [Test]
        public void FinalAnswersAreNotRetried () {
            link.Start ();
            link.HandleBindResponse (new DatagramBindResponse (0, binds[0], DatagramBindStatus.Unavailable, "", "", 0, "", DatagramTransport.None));
            Tick (60);
            Assert.AreEqual (1, binds.Count, "Unavailable");

            link.Stop ();
            binds.Clear ();
            link.Start ();
            link.HandleBindRefused ("unsupported by server");
            Tick (60);
            Assert.AreEqual (1, binds.Count, "refused");

            link.Stop ();
            binds.Clear ();
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebTransport, url: ""));
            Tick (60);
            Assert.AreEqual (1, binds.Count, "nothing in common");
        }

        [Test]
        public void StopCancelsTheFirstBindRetry () {
            link.Start ();
            Tick (1.6);
            link.Stop ();
            Tick (60);
            Assert.AreEqual (1, binds.Count);
        }

        [Test]
        public void UnavailableAndRefusedAndSilentServersStayOnTheWebSocket () {
            link.Start ();
            link.HandleBindResponse (new DatagramBindResponse (0, binds[0], DatagramBindStatus.Unavailable, "", "", 0, "", DatagramTransport.None));
            Assert.AreEqual ("unavailable", link.Reason);

            link.Stop ();
            link.Start ();
            link.HandleBindRefused ("unsupported by server");
            Assert.AreEqual ("unsupported by server", link.Reason);

            link.Stop ();
            link.Start ();
            Tick (1.4);
            Assert.IsTrue (link.IsBindPending);
            Tick (0.2);
            Assert.IsFalse (link.IsBindPending);
            Assert.AreEqual ("no answer", link.Reason);
            Assert.IsEmpty (connector.Opened);
        }

        [Test]
        public void IgnoresForeignOrLateBindResponses () {
            link.Start ();
            Assert.IsFalse (link.HandleBindResponse (Ok (binds[0] + 99, DatagramTransport.WebRtc)));
            Tick (2);
            Assert.IsFalse (link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc)), "answered after the timeout");
            Assert.IsEmpty (connector.Opened);
        }

        [Test]
        public void SendsOnlyFramesThatFit () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc, max: 100));
            Assert.IsFalse (link.TrySend (Unreliable (50)), "not open yet");
            var ch = connector.Last;
            ch.OnOpen ();
            Assert.AreEqual (100, link.MaxDatagramSize);
            Assert.IsTrue (link.TrySend (Unreliable (100)));
            Assert.IsFalse (link.TrySend (Unreliable (101)), "oversize goes over the WebSocket");
            Assert.AreEqual (1, ch.Sent.Count);
            ch.Full = true;
            Assert.IsTrue (link.TrySend (Unreliable (40)), "congestion drops; it does not move to the WebSocket");
            Assert.AreEqual (1, link.Stats.Dropped);
        }

        [Test]
        public void AcceptsFastRpcFramesInboundAndSendsThem () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc));
            var ch = connector.Last;
            ch.OnOpen ();
            var fast = new byte[12];
            fast[0] = (byte) RoomMessageType.UnreliableRPC;
            ch.OnFrame (new ArraySegment<byte> (fast));
            Assert.AreEqual (1, received.Count);
            Assert.AreEqual (0, link.Stats.Rejected);
            Assert.IsTrue (link.TrySend (new ArraySegment<byte> (fast)));
            Assert.IsTrue (DatagramLink.IsDatagramType ((byte) RoomMessageType.UnreliableRPC));
            Assert.IsFalse (DatagramLink.IsDatagramType ((byte) RoomMessageType.ReliableRPC));
        }

        [Test]
        public void DropsNonUnreliableInboundFrames () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc));
            var ch = connector.Last;
            ch.OnOpen ();
            ch.OnFrame (Unreliable (12));
            var reliable = new byte[12];
            reliable[0] = (byte) RoomMessageType.Reliable;
            ch.OnFrame (new ArraySegment<byte> (reliable));
            var highByte = new byte[12];
            highByte[0] = (byte) RoomMessageType.Unreliable;
            highByte[1] = 1;
            ch.OnFrame (new ArraySegment<byte> (highByte));
            ch.OnFrame (Unreliable (7));
            Assert.AreEqual (1, received.Count);
            Assert.AreEqual (1, link.Stats.Received);
            Assert.AreEqual (3, link.Stats.Rejected);
        }

        [Test]
        public void RebindsAfterTheChannelClosesWithBackoff () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc));
            connector.Last.OnOpen ();
            Tick (1);
            connector.Last.OnClose ();
            Assert.AreEqual (SyncVerseTransport.WebSocket, link.Transport);
            Assert.AreEqual ("WebSocket:channel closed", changes[changes.Count - 1]);
            Tick (0.9);
            Assert.AreEqual (1, binds.Count);
            Tick (0.2);
            Assert.AreEqual (2, binds.Count, "1 s");
            // The rebind fails: next try after 2 s.
            link.HandleBindRefused ("unsupported by server");
            Tick (1.9);
            Assert.AreEqual (2, binds.Count);
            Tick (0.2);
            Assert.AreEqual (3, binds.Count, "2 s");
            link.HandleBindResponse (Ok (binds[2], DatagramTransport.WebRtc));
            connector.Last.OnOpen ();
            Assert.AreEqual (SyncVerseTransport.WebRtc, link.Transport);
        }

        [Test]
        public void GivesUpAfterEightRebindsInARow () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc));
            connector.Last.OnOpen ();
            connector.Last.OnClose ();
            for (int i = 0; i < 20; i++) {
                Tick (31);
                if (link.IsBindPending) link.HandleBindRefused ("x");
            }
            Assert.AreEqual (1 + 8, binds.Count);
        }

        [Test]
        public void StopClosesAndForgetsEverything () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc));
            var ch = connector.Last;
            ch.OnOpen ();
            link.Stop ();
            Assert.IsTrue (ch.Closed);
            Assert.AreEqual (SyncVerseTransport.WebSocket, link.Transport);
            Assert.AreEqual ("off", link.Reason);
            Tick (60);
            Assert.AreEqual (1, binds.Count);
        }

        [Test]
        public void ChannelOpeningAfterStopIsClosed () {
            link.Start ();
            link.HandleBindResponse (Ok (binds[0], DatagramTransport.WebRtc));
            var ch = connector.Last;
            link.Stop ();
            Assert.IsTrue (ch.Closed, "the half-open channel is cancelled");
        }

        [Test]
        public void BindRefusalMatchesOnlyTheBindError () {
            Assert.IsTrue (SyncVerseRoom.IsBindRefusal (new ErrorEvent (RoomErrorCode.InvalidMessage, "Unknown message type 13"), true));
            Assert.IsFalse (SyncVerseRoom.IsBindRefusal (new ErrorEvent (RoomErrorCode.InvalidMessage, "Unknown message type 10"), false));
            Assert.IsTrue (SyncVerseRoom.IsBindRefusal (new ErrorEvent (RoomErrorCode.NotJoined, "Not joined"), false));
            Assert.IsFalse (SyncVerseRoom.IsBindRefusal (new ErrorEvent (RoomErrorCode.NotJoined, "Not joined"), true), "a pending voice grant claims it");
        }

        [Test]
        public void RtcSignalUrlMatchesTheJsSdk () {
            Assert.AreEqual ("http://h:9000/rtc", DatagramConnectors.RtcSignalUrl ("ws://h:9000/rooms/a"));
            Assert.AreEqual ("https://relay.example/rtc", DatagramConnectors.RtcSignalUrl ("wss://relay.example/rooms/a?x=1"));
        }

        [Test]
        public void WithoutNativeWebRtcTheEditorHasNoSideChannel () {
            Assert.AreEqual (DatagramTransport.None, DatagramConnectors.For (false).Supported);
            if (!DatagramConnectors.HasNativeWebRtc) Assert.AreSame (NullDatagramConnector.Instance, DatagramConnectors.Default);
        }
    }
}
