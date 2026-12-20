using System;
using System.Collections.Generic;

namespace SyncVerse.Editor {
    /// <summary>A copy of the live SDK state taken once per refresh (pure data, so the model is testable without Play Mode).</summary>
    internal struct DiagnosticsSnapshot {
        public bool IsPlaying;

        // Room (the current one, or the last one seen this Play session so its errors stay visible).
        public bool HasRoom;
        public RoomState RoomState;
        public string RoomName;
        public string RoomId;
        public string RoomServer;
        public int PlayerId;
        public string NickName;
        public int MasterClientId;
        public string MasterClientName;
        public bool IsMasterClient;
        public int PlayerCount;
        public int MaxPlayers;
        public int Ping;
        public int LastRoundTrip;
        public long FramesIn;
        public long FramesOut;
        public long BytesIn;
        public long BytesOut;
        public int ReplayedOnJoin;
        public int ViewCount;
        public string Transport;
        public bool Kicked;
        /// <summary>The kick came from the master client (KickedEvent), not from a server error.</summary>
        public bool KickedByMaster;
        public string KickMessage;
        public bool HasConnectError;
        public ConnectErrorCode ConnectErrorCode;
        public string ConnectErrorMessage;

        // Master (lobby connection), when no room is open yet.
        public bool HasMaster;
        public bool MasterConnected;
        public bool MasterConnecting;
        public bool MasterWasConnected;
        public double MasterConnectingSeconds;
        public string MasterUrl;
        public int LobbyRoomCount;
        public bool HasMasterError;
        public ConnectErrorCode MasterErrorCode;
        public string MasterErrorMessage;
    }

    /// <summary>
    /// Picks the panel's empty / waiting / live / error state from a snapshot. Order matters: a refusal or kick explains
    /// a dead room better than "disconnected", and a room outranks the lobby connection.
    /// </summary>
    internal static class PanelStateSelector {
        public const double ConnectTimeoutSeconds = 10;

        public static PanelState Select (DiagnosticsSnapshot s) {
            if (!s.IsPlaying && !s.HasRoom && !s.HasMaster) {
                return Make (PanelKind.Empty, "Not connected", "Press Play to see live stats, or open the setup wizard to connect this project.", PanelAction.OpenWizard, "Open setup wizard");
            }
            if (s.HasRoom) {
                if (s.HasConnectError) {
                    return Make (PanelKind.Error, "The room refused the connection", Explain (s.ConnectErrorCode, s.ConnectErrorMessage), PanelAction.None, null);
                }
                if (s.Kicked) {
                    return Make (PanelKind.Error, "Kicked from the room",
                        (s.KickedByMaster && string.IsNullOrEmpty (s.KickMessage) ? "The master client kicked this player."
                            : string.IsNullOrEmpty (s.KickMessage) ? "The server removed this player." : "Server: " + s.KickMessage) + " Join again from your game to continue.",
                        PanelAction.None, null);
                }
                switch (s.RoomState) {
                    case RoomState.Joined:
                        return Make (PanelKind.Live, "Joined " + RoomLabel (s), PlayerLine (s), PanelAction.None, null);
                    case RoomState.Joining:
                        return Make (PanelKind.Waiting, "Joining " + RoomLabel (s), "Connected; waiting for the server to accept the player.", PanelAction.None, null);
                    case RoomState.Connected:
                        return Make (PanelKind.Waiting, "Connected to " + RoomLabel (s), "Not a player yet. Call room.Join(nickName) to join.", PanelAction.None, null);
                    case RoomState.Connecting:
                        return Make (PanelKind.Waiting, "Connecting to " + RoomLabel (s), string.IsNullOrEmpty (s.RoomServer) ? "Opening the room connection..." : "Opening " + s.RoomServer + "...", PanelAction.None, null);
                    default:
                        // A deliberate leave keeps the lobby connection: show the lobby, not a dead room.
                        if (s.IsPlaying && !(s.HasMaster && s.MasterConnected)) {
                            return Make (PanelKind.Empty, "Disconnected from " + RoomLabel (s), "The room connection closed. Join again from your game, or restart Play Mode.", PanelAction.None, null);
                        }
                        break;
                }
            }
            if (s.HasMaster && s.IsPlaying) {
                if (s.HasMasterError) {
                    return Make (PanelKind.Error, "The server refused the connection", Explain (s.MasterErrorCode, s.MasterErrorMessage), PanelAction.OpenWizard, "Open setup wizard");
                }
                if (s.MasterConnecting) {
                    if (s.MasterConnectingSeconds > ConnectTimeoutSeconds) {
                        return Make (PanelKind.Error, "No answer from the server", NoAnswer (s.MasterUrl, true), PanelAction.OpenWizard, "Open setup wizard");
                    }
                    return Make (PanelKind.Waiting, "Connecting to the server", "Opening " + Display (s.MasterUrl) + "...", PanelAction.None, null);
                }
                if (s.MasterConnected) {
                    return Make (PanelKind.Live, "In the lobby",
                        "Connected to the server (" + s.LobbyRoomCount + (s.LobbyRoomCount == 1 ? " room" : " rooms") + " listed). Create or join a room to see room stats.",
                        PanelAction.None, null);
                }
                if (!s.MasterWasConnected) {
                    return Make (PanelKind.Error, "Could not reach the server", NoAnswer (s.MasterUrl, false), PanelAction.OpenWizard, "Open setup wizard");
                }
                return Make (PanelKind.Empty, "Disconnected from the server", "The lobby connection closed. Connect again from your game.", PanelAction.None, null);
            }
            if (s.IsPlaying) {
                return Make (PanelKind.Empty, "Playing, but not connected",
                    "Nothing in this scene called SyncVerseMaster.Connect(). Open the Quickstart sample scene, or connect from your own script.",
                    PanelAction.OpenWizard, "Open setup wizard");
            }
            return Make (PanelKind.Empty, "Not connected", "Press Play to see live stats, or open the setup wizard to connect this project.", PanelAction.OpenWizard, "Open setup wizard");
        }

        static string Explain (ConnectErrorCode code, string message) {
            string why = ConnectError.Describe (code);
            return string.IsNullOrEmpty (message) ? why : why + " (server: " + message + ")";
        }

        static string NoAnswer (string url, bool timedOut) {
            string where = Display (url);
            bool local = url != null && (url.Contains ("localhost") || url.Contains ("127.0.0.1"));
            return (timedOut ? "Nothing answered at " + where + " for 10 s. " : "Nothing answered at " + where + ". ")
                + (local ? SetupWizardModel.LocalServerHint : "Check the URL in the setup wizard and that the server is running.");
        }

        /// <summary>The master URL without its query (protocol, appId, token) for display.</summary>
        public static string Display (string url) {
            if (string.IsNullOrEmpty (url)) return "the server";
            int q = url.IndexOf ('?');
            return q < 0 ? url : url.Substring (0, q);
        }

        static string RoomLabel (DiagnosticsSnapshot s) {
            if (!string.IsNullOrEmpty (s.RoomName)) return "\"" + s.RoomName + "\"";
            return string.IsNullOrEmpty (s.RoomId) ? "the room" : "room " + s.RoomId;
        }

        static string PlayerLine (DiagnosticsSnapshot s) {
            string who = string.IsNullOrEmpty (s.NickName) ? "player #" + s.PlayerId : s.NickName + " (#" + s.PlayerId + ")";
            return "You are " + who + (s.IsMasterClient ? ", the master client." : ".");
        }

        static PanelState Make (PanelKind kind, string title, string message, PanelAction action, string actionLabel) {
            return new PanelState { Kind = kind, Title = title, Message = message, Action = action, ActionLabel = actionLabel ?? string.Empty };
        }
    }

    /// <summary>
    /// The Diagnostics panel's view-model: feed it a snapshot per refresh, read <see cref="State"/>, <see cref="Rows"/> and
    /// the histories. Pure C#; the window only copies SDK state in and draws what comes out.
    /// </summary>
    internal sealed class DiagnosticsModel {
        public const int HistoryLength = 60;

        readonly RateMeter framesIn = new RateMeter ();
        readonly RateMeter framesOut = new RateMeter ();
        readonly RateMeter bytesIn = new RateMeter ();
        readonly RateMeter bytesOut = new RateMeter ();
        string roomKey;

        public PanelState State { get; private set; }
        public List<DiagnosticsRow> Rows { get; } = new List<DiagnosticsRow> ();
        public History PingHistory { get; } = new History (HistoryLength);
        public History InHistory { get; } = new History (HistoryLength);
        public History OutHistory { get; } = new History (HistoryLength);
        public double InPerSecond => framesIn.Rate;
        public double OutPerSecond => framesOut.Rate;

        /// <summary>Pushes one value per series into the histories; call about once a second.</summary>
        public void Sample () {
            if (State.Kind != PanelKind.Live || Rows.Count == 0) return;
            InHistory.Push ((float) framesIn.Rate);
            OutHistory.Push ((float) framesOut.Rate);
            PingHistory.Push (lastPing < 0 ? 0 : lastPing);
        }

        int lastPing = -1;

        public void Update (DiagnosticsSnapshot s, double now) {
            State = PanelStateSelector.Select (s);
            Rows.Clear ();

            string key = s.HasRoom ? (s.RoomId ?? string.Empty) + "|" + (s.RoomServer ?? string.Empty) : null;
            if (key != roomKey) {
                roomKey = key;
                framesIn.Reset ();
                framesOut.Reset ();
                bytesIn.Reset ();
                bytesOut.Reset ();
                PingHistory.Clear ();
                InHistory.Clear ();
                OutHistory.Clear ();
            }
            if (!s.HasRoom || s.RoomState == RoomState.Disconnected) {
                lastPing = -1;
                return;
            }
            framesIn.Add (now, s.FramesIn);
            framesOut.Add (now, s.FramesOut);
            bytesIn.Add (now, s.BytesIn);
            bytesOut.Add (now, s.BytesOut);
            lastPing = s.Ping;

            Add ("Connection", s.RoomState.ToString (), "Disconnected → Connecting → Connected → Joining → Joined.", s.RoomState == RoomState.Joined ? Severity.Good : Severity.Warning);
            Add ("Room", RoomValue (s), "Room name and id.\nServer: " + (string.IsNullOrEmpty (s.RoomServer) ? "-" : s.RoomServer), Severity.Neutral);
            Add ("Player id", s.RoomState == RoomState.Joined ? "#" + s.PlayerId + (string.IsNullOrEmpty (s.NickName) ? string.Empty : "  " + s.NickName) : "-",
                "Your player id in this room (the ownerId in every frame you send).", Severity.Neutral);
            Add ("Master client", MasterValue (s), "The player who owns scene objects and may change room options. Moves to another player when they leave.", Severity.Neutral);
            Add ("Players", s.MaxPlayers > 0 ? s.PlayerCount + " / " + s.MaxPlayers : s.PlayerCount.ToString (), "Players in the room / maximum.", Severity.Neutral);
            Add ("Ping", s.Ping < 0 ? "measuring..." : s.Ping + " ms" + (s.LastRoundTrip >= 0 ? "   (last " + s.LastRoundTrip + " ms)" : string.Empty),
                "Smoothed round trip to the room server (Ping/Pong every 2 s). Under 100 ms is good, over 250 ms players will notice.", PingSeverity (s.Ping));
            Add ("Messages in", FormatRate (framesIn.Rate) + " /s", "Frames received per second (state sync, RPCs, events). Total: " + s.FramesIn + ".", Severity.Neutral);
            Add ("Messages out", FormatRate (framesOut.Rate) + " /s", "Frames sent per second. Total: " + s.FramesOut + ".", Severity.Neutral);
            Add ("Bandwidth", FormatBytes (bytesIn.Rate) + "/s in   " + FormatBytes (bytesOut.Rate) + "/s out", "Payload bytes per second, without WebSocket/TCP overhead.", Severity.Neutral);
            Add ("Buffered log", s.ReplayedOnJoin + (s.ReplayedOnJoin == 1 ? " entry" : " entries") + " replayed on join",
                "Instantiates and buffered RPCs the server replayed when you joined (its log size at that moment). Large logs slow down late joins.",
                s.ReplayedOnJoin > 500 ? Severity.Warning : Severity.Neutral);
            Add ("Network objects", s.ViewCount.ToString (), "SyncVerseViews known in this room (scene objects and instantiated prefabs).", Severity.Neutral);
            Add ("Transport", string.IsNullOrEmpty (s.Transport) ? "WebSocket" : s.Transport, "WebSocket, or the datagram side channel for unreliable state when available.", Severity.Neutral);
        }

        void Add (string label, string value, string tooltip, Severity severity) {
            Rows.Add (new DiagnosticsRow { Label = label, Value = value, Tooltip = tooltip, Severity = severity });
        }

        static string RoomValue (DiagnosticsSnapshot s) {
            if (string.IsNullOrEmpty (s.RoomName)) return s.RoomId ?? "-";
            return string.IsNullOrEmpty (s.RoomId) || s.RoomId == s.RoomName ? s.RoomName : s.RoomName + "  (" + s.RoomId + ")";
        }

        static string MasterValue (DiagnosticsSnapshot s) {
            if (s.MasterClientId == 0) return "-";
            if (s.IsMasterClient) return "#" + s.MasterClientId + "  you";
            return "#" + s.MasterClientId + (string.IsNullOrEmpty (s.MasterClientName) ? string.Empty : "  " + s.MasterClientName);
        }

        public static Severity PingSeverity (int ms) {
            if (ms < 0) return Severity.Neutral;
            if (ms < 100) return Severity.Good;
            if (ms < 250) return Severity.Warning;
            return Severity.Bad;
        }

        public static string FormatRate (double perSecond) {
            return perSecond < 10 ? perSecond.ToString ("0.0", System.Globalization.CultureInfo.InvariantCulture) : Math.Round (perSecond).ToString ("0", System.Globalization.CultureInfo.InvariantCulture);
        }

        public static string FormatBytes (double bytes) {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            if (bytes < 1024) return Math.Round (bytes).ToString ("0", c) + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024).ToString ("0.0", c) + " KB";
            return (bytes / (1024 * 1024)).ToString ("0.00", c) + " MB";
        }
    }
}
