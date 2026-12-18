#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AOT;

namespace SyncVerse {
    /// <summary>
    /// WebGL players: WebRTC data channels and WebTransport datagrams through <c>Plugins/SyncVerseDatagram.jslib</c>.
    /// Browser callbacks are queued and delivered from <see cref="Pump"/> so SDK code runs inside the frame like the
    /// WebSocket does.
    /// </summary>
    internal sealed class WebGLDatagramConnector : IDatagramConnector {
        public static readonly WebGLDatagramConnector Instance = new WebGLDatagramConnector ();

        [DllImport ("__Internal")] static extern int SyncVerseDg_Caps ();
        [DllImport ("__Internal")] static extern int SyncVerseDg_Open (int kind, string url, string token, string certHash, string roomUrl, int transports, int timeoutMs,
            Action<int> openCb, Action<int, IntPtr> failCb, Action<int, IntPtr, int> msgCb, Action<int> closeCb);
        [DllImport ("__Internal")] static extern bool SyncVerseDg_Send (int handle, byte[] array, int offset, int length);
        [DllImport ("__Internal")] static extern int SyncVerseDg_Dropped (int handle);
        [DllImport ("__Internal")] static extern void SyncVerseDg_Close (int handle);

        enum EvKind { Open, Fail, Frame, Close }

        struct Ev {
            public EvKind Kind;
            public int Handle;
            public string Text;
            public byte[] Data;
            public int Length;
        }

        static readonly Dictionary<int, Channel> channels = new Dictionary<int, Channel> ();
        static readonly Queue<Ev> events = new Queue<Ev> ();
        int caps = -1;

        public DatagramTransport Supported {
            get {
                if (caps < 0) {
                    try {
                        caps = SyncVerseDg_Caps ();
                    } catch (Exception) {
                        caps = 0;
                    }
                }
                return (DatagramTransport) caps;
            }
        }

        public IDatagramChannel Open (SyncVerseTransport kind, DatagramBind bind, int timeoutMs) {
            int k = kind == SyncVerseTransport.WebRtc ? 2 : 1;
            int handle = SyncVerseDg_Open (k, bind.Url ?? "", bind.Token ?? "", bind.CertHash ?? "", bind.RoomUrl ?? "", (int) bind.Transports, timeoutMs,
                OnOpenCb, OnFailCb, OnMessageCb, OnCloseCb);
            var ch = new Channel (handle, kind);
            channels[handle] = ch;
            return ch;
        }

        public void Pump () {
            while (events.Count > 0) {
                var ev = events.Dequeue ();
                try {
                    if (!channels.TryGetValue (ev.Handle, out var ch)) continue;
                    switch (ev.Kind) {
                        case EvKind.Open:
                            ch.OnOpen?.Invoke ();
                            break;
                        case EvKind.Fail:
                            channels.Remove (ev.Handle);
                            ch.Closed = true;
                            ch.OnFail?.Invoke (ev.Text);
                            break;
                        case EvKind.Frame:
                            ch.OnFrame?.Invoke (new ArraySegment<byte> (ev.Data, 0, ev.Length));
                            break;
                        case EvKind.Close:
                            ch.Close ();
                            ch.OnClose?.Invoke ();
                            break;
                    }
                } catch (Exception ex) {
                    SyncVerseLog.Error ("Datagram channel callback threw: " + ex);
                } finally {
                    if (ev.Data != null) ArrayPool<byte>.Shared.Return (ev.Data);
                }
            }
        }

        [MonoPInvokeCallback (typeof (Action<int>))]
        static void OnOpenCb (int handle) {
            events.Enqueue (new Ev { Kind = EvKind.Open, Handle = handle });
        }

        [MonoPInvokeCallback (typeof (Action<int, IntPtr>))]
        static void OnFailCb (int handle, IntPtr reason) {
            events.Enqueue (new Ev { Kind = EvKind.Fail, Handle = handle, Text = Marshal.PtrToStringUTF8 (reason) });
        }

        [MonoPInvokeCallback (typeof (Action<int, IntPtr, int>))]
        static void OnMessageCb (int handle, IntPtr ptr, int length) {
            if (!channels.ContainsKey (handle)) return;
            var data = ArrayPool<byte>.Shared.Rent (Math.Max (1, length));
            Marshal.Copy (ptr, data, 0, length);
            events.Enqueue (new Ev { Kind = EvKind.Frame, Handle = handle, Data = data, Length = length });
        }

        [MonoPInvokeCallback (typeof (Action<int>))]
        static void OnCloseCb (int handle) {
            events.Enqueue (new Ev { Kind = EvKind.Close, Handle = handle });
        }

        sealed class Channel : IDatagramChannel {
            readonly int handle;
            public bool Closed;
            int droppedAtClose;

            public Channel (int handle, SyncVerseTransport kind) {
                this.handle = handle;
                Kind = kind;
            }

            public SyncVerseTransport Kind { get; }
            public Action OnOpen { get; set; }
            public Action<string> OnFail { get; set; }
            public Action<ArraySegment<byte>> OnFrame { get; set; }
            public Action OnClose { get; set; }

            public int Dropped => Closed ? droppedAtClose : SyncVerseDg_Dropped (handle);

            public bool Send (ArraySegment<byte> frame) {
                if (Closed) return false;
                return SyncVerseDg_Send (handle, frame.Array, frame.Offset, frame.Count);
            }

            public void Close () {
                if (Closed) return;
                droppedAtClose = SyncVerseDg_Dropped (handle);
                Closed = true;
                channels.Remove (handle);
                SyncVerseDg_Close (handle);
            }
        }
    }
}
#endif
