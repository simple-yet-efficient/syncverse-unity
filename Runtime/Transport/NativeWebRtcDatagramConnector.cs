#if SYNCVERSE_WEBRTC && !UNITY_WEBGL
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Unity.WebRTC;
using UnityEngine;
using UnityEngine.Networking;

namespace SyncVerse {
    /// <summary>
    /// Android, iOS, desktop players and the editor, with <c>com.unity.webrtc</c> 3.0+ installed and
    /// <see cref="SyncVerseSettings.NativeWebRtc"/> on: a WebRTC data channel (unordered, no retransmits) to the room
    /// server, signalled like the browser SDKs (offer as text/plain to <c>POST &lt;room origin&gt;/rtc?bind=&lt;token&gt;</c>,
    /// the answer comes back with every server candidate; no trickle). WebRTC only: native players have no WebTransport.
    /// Everything runs on the main thread from <see cref="Pump"/>; a failure at any step falls back to the WebSocket.
    /// </summary>
    internal sealed class NativeWebRtcDatagramConnector : IDatagramConnector {
        public static readonly NativeWebRtcDatagramConnector Instance = new NativeWebRtcDatagramConnector ();

        /// <summary>ICE servers for this side. Default none: the server's own candidates must be reachable.</summary>
        public static RTCIceServer[] IceServers = new RTCIceServer[0];

        readonly List<Channel> pending = new List<Channel> ();

        public DatagramTransport Supported => DatagramTransport.WebRtc;

        public IDatagramChannel Open (SyncVerseTransport kind, DatagramBind bind, int timeoutMs) {
            if (kind != SyncVerseTransport.WebRtc) throw new NotSupportedException ("native players open WebRTC only");
            var ch = new Channel (bind, timeoutMs);
            pending.Add (ch);
            return ch;
        }

        public void Pump () {
            for (int i = pending.Count - 1; i >= 0; i--) {
                bool alive;
                try {
                    alive = pending[i].Step ();
                } catch (Exception ex) {
                    alive = pending[i].Fail (ex.Message);
                }
                if (!alive) pending.RemoveAt (i);
            }
        }

        enum Stage { Start, Offer, SetLocal, Gather, Post, SetRemote, WaitOpen, Open, Done }

        sealed class Channel : IDatagramChannel {
            const ulong MaxBuffered = 65536; // ~64 KB queued means the path is congested: drop state instead of queueing it.

            readonly DatagramBind bind;
            readonly double deadline;
            readonly Queue<byte[]> inbox = new Queue<byte[]> ();
            Stage stage = Stage.Start;
            RTCPeerConnection pc;
            RTCDataChannel dc;
            RTCSessionDescriptionAsyncOperation offerOp;
            RTCSetSessionDescriptionAsyncOperation setOp;
            UnityWebRequest req;
            double gatherUntil;
            bool dcOpen, dcClosed, pcFailed;

            public Channel (DatagramBind bind, int timeoutMs) {
                this.bind = bind;
                deadline = Time.realtimeSinceStartupAsDouble + Math.Max (1, timeoutMs) / 1000.0;
            }

            public SyncVerseTransport Kind => SyncVerseTransport.WebRtc;
            public int Dropped { get; private set; }
            public Action OnOpen { get; set; }
            public Action<string> OnFail { get; set; }
            public Action<ArraySegment<byte>> OnFrame { get; set; }
            public Action OnClose { get; set; }

            /// <summary>Advances setup or delivers frames. False once the channel is finished (failed, closed or silenced).</summary>
            public bool Step () {
                if (stage == Stage.Done) return false;
                if (stage != Stage.Open && Time.realtimeSinceStartupAsDouble > deadline) return Fail ("timeout");
                switch (stage) {
                    case Stage.Start: {
                        var config = new RTCConfiguration { iceServers = IceServers ?? new RTCIceServer[0] };
                        pc = new RTCPeerConnection (ref config);
                        pc.OnConnectionStateChange = (s) => {
                            if (s == RTCPeerConnectionState.Failed || s == RTCPeerConnectionState.Closed) pcFailed = true;
                        };
                        dc = pc.CreateDataChannel ("sv", new RTCDataChannelInit { ordered = false, maxRetransmits = 0 });
                        dc.OnOpen = () => dcOpen = true;
                        dc.OnClose = () => dcClosed = true;
                        dc.OnMessage = (bytes) => {
                            lock (inbox) inbox.Enqueue (bytes);
                        };
                        offerOp = pc.CreateOffer ();
                        stage = Stage.Offer;
                        return true;
                    }
                    case Stage.Offer: {
                        if (!offerOp.IsDone) return true;
                        if (offerOp.IsError) return Fail ("offer: " + offerOp.Error.message);
                        var offer = offerOp.Desc;
                        setOp = pc.SetLocalDescription (ref offer);
                        stage = Stage.SetLocal;
                        return true;
                    }
                    case Stage.SetLocal:
                        if (!setOp.IsDone) return true;
                        if (setOp.IsError) return Fail ("local description: " + setOp.Error.message);
                        // Host candidates only by default: gathering is quick, but cap it anyway (like the browser SDKs).
                        gatherUntil = Time.realtimeSinceStartupAsDouble + 0.4;
                        stage = Stage.Gather;
                        return true;
                    case Stage.Gather: {
                        if (pc.GatheringState != RTCIceGatheringState.Complete && Time.realtimeSinceStartupAsDouble < gatherUntil) return true;
                        string url = DatagramConnectors.RtcSignalUrl (bind.RoomUrl);
                        url += (url.Contains ("?") ? "&" : "?") + "bind=" + Uri.EscapeDataString (bind.Token ?? "");
                        var body = Encoding.UTF8.GetBytes (pc.LocalDescription.sdp ?? "");
                        req = new UnityWebRequest (url, "POST", new DownloadHandlerBuffer (), new UploadHandlerRaw (body) { contentType = "text/plain" });
                        req.SetRequestHeader ("Content-Type", "text/plain");
                        req.SendWebRequest ();
                        stage = Stage.Post;
                        return true;
                    }
                    case Stage.Post: {
                        if (!req.isDone) return true;
                        bool ok = req.result == UnityWebRequest.Result.Success;
                        long code = req.responseCode;
                        string sdp = ok ? req.downloadHandler.text : null;
                        req.Dispose ();
                        req = null;
                        if (!ok) return Fail ("rtc signalling " + code);
                        var answer = new RTCSessionDescription { type = RTCSdpType.Answer, sdp = sdp };
                        setOp = pc.SetRemoteDescription (ref answer);
                        stage = Stage.SetRemote;
                        return true;
                    }
                    case Stage.SetRemote:
                        if (!setOp.IsDone) return true;
                        if (setOp.IsError) return Fail ("remote description: " + setOp.Error.message);
                        stage = Stage.WaitOpen;
                        return true;
                    case Stage.WaitOpen:
                        // ICE or DTLS failed: say so now instead of waiting out the budget.
                        if (pcFailed) return Fail ("rtc connection failed");
                        if (dcClosed) return Fail ("data channel closed");
                        if (!dcOpen && dc.ReadyState != RTCDataChannelState.Open) return true;
                        stage = Stage.Open;
                        OnOpen?.Invoke ();
                        return stage == Stage.Open;
                    case Stage.Open:
                        while (stage == Stage.Open) {
                            byte[] frame;
                            lock (inbox) {
                                if (inbox.Count == 0) break;
                                frame = inbox.Dequeue ();
                            }
                            OnFrame?.Invoke (new ArraySegment<byte> (frame));
                        }
                        if (stage != Stage.Open) return false; // closed from a frame handler
                        if (dcClosed || pcFailed || dc.ReadyState == RTCDataChannelState.Closed) {
                            Kill ();
                            stage = Stage.Done;
                            OnClose?.Invoke ();
                            return false;
                        }
                        return true;
                }
                return false;
            }

            public bool Send (ArraySegment<byte> frame) {
                if (stage != Stage.Open || dc == null || dc.ReadyState != RTCDataChannelState.Open) return false;
                if (dc.BufferedAmount >= MaxBuffered) {
                    Dropped++;
                    return true;
                }
                // Pinned instead of copied: no allocation per state frame.
                var h = GCHandle.Alloc (frame.Array, GCHandleType.Pinned);
                try {
                    dc.Send (IntPtr.Add (h.AddrOfPinnedObject (), frame.Offset), frame.Count);
                } finally {
                    h.Free ();
                }
                return true;
            }

            public void Close () {
                if (stage == Stage.Done) return;
                stage = Stage.Done;
                Kill ();
            }

            /// <summary>Gives up during setup: cleans up, then reports <paramref name="why"/> once. Always false.</summary>
            internal bool Fail (string why) {
                if (stage == Stage.Done) return false;
                stage = Stage.Done;
                Kill ();
                OnFail?.Invoke (why);
                return false;
            }

            void Kill () {
                if (req != null) {
                    try { req.Abort (); } catch (Exception) { /* finished */ }
                    req.Dispose ();
                    req = null;
                }
                if (dc != null) {
                    dc.OnOpen = null;
                    dc.OnClose = null;
                    dc.OnMessage = null;
                    try { dc.Close (); } catch (Exception) { /* closed */ }
                    dc.Dispose ();
                    dc = null;
                }
                if (pc != null) {
                    pc.OnConnectionStateChange = null;
                    try { pc.Close (); } catch (Exception) { /* closed */ }
                    pc.Dispose ();
                    pc = null;
                }
                lock (inbox) inbox.Clear ();
            }
        }
    }
}
#endif
