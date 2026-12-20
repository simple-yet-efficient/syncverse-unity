using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SyncVerse.Editor {
    /// <summary>
    /// Window > SyncVerse > Diagnostics: the live state of the current room in Play Mode (connection, room, player id,
    /// master client, ping, messages in/out per second, buffered log size). Copies SDK state into a
    /// <see cref="DiagnosticsSnapshot"/> four times a second; <see cref="DiagnosticsModel"/> decides what to show.
    /// </summary>
    public sealed class DiagnosticsWindow : EditorWindow {
        const long RefreshMs = 250;

        readonly DiagnosticsModel model = new DiagnosticsModel ();
        SyncVerseRoom lastRoom;      // kept after a disconnect so a refusal or kick stays on screen
        double lastSample;
        bool builtForDark;
        IVisualElementScheduledItem ticker;

        VisualElement bannerHost, liveSection, statsCard, chartsRow;
        PanelStyle.Bars inBars, outBars, pingBars;
        readonly System.Collections.Generic.List<PanelStyle.StatRow> statRows = new System.Collections.Generic.List<PanelStyle.StatRow> ();
        PanelKind shownKind = (PanelKind) (-1);
        string shownTitle, shownMessage;

        [MenuItem ("Window/SyncVerse/Diagnostics", false, 2001)]
        public static void Open () {
            var w = GetWindow<DiagnosticsWindow> ();
            w.titleContent = PanelStyle.TitleContent ("SyncVerse Diagnostics");
            w.minSize = new Vector2 (380, 360);
            w.Show ();
        }

        void OnEnable () {
            titleContent = PanelStyle.TitleContent ("SyncVerse Diagnostics");
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        void OnDisable () {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        }

        void OnPlayModeChanged (PlayModeStateChange change) {
            if (change == PlayModeStateChange.EnteredPlayMode || change == PlayModeStateChange.EnteredEditMode) lastRoom = null;
            Tick ();
        }

        public void CreateGUI () {
            builtForDark = PanelStyle.IsDark;
            shownKind = (PanelKind) (-1);
            statRows.Clear ();
            var scroll = PanelStyle.Root (rootVisualElement, "Diagnostics", "Live room state in Play Mode", SetupWizardWindow.PackageVersion ());

            bannerHost = new VisualElement ();
            scroll.Add (bannerHost);

            liveSection = new VisualElement ();
            chartsRow = PanelStyle.HRow ();
            chartsRow.style.alignItems = Align.FlexStart;
            var charts = PanelStyle.Card ();
            charts.Add (PanelStyle.SectionTitle ("LAST 60 SECONDS"));
            var p = PanelStyle.Colors;
            inBars = new PanelStyle.Bars ("Messages in /s", p.Accent, DiagnosticsModel.HistoryLength, 5, "Frames received per second, one bar per second.");
            outBars = new PanelStyle.Bars ("Messages out /s", p.Good, DiagnosticsModel.HistoryLength, 5, "Frames sent per second, one bar per second.");
            pingBars = new PanelStyle.Bars ("Ping ms", p.Warning, DiagnosticsModel.HistoryLength, 100, "Round trip to the room server, one bar per second.");
            pingBars.style.marginRight = 0;
            chartsRow.Add (inBars);
            chartsRow.Add (outBars);
            chartsRow.Add (pingBars);
            charts.Add (chartsRow);
            liveSection.Add (charts);

            statsCard = PanelStyle.Card ();
            statsCard.Add (PanelStyle.SectionTitle ("ROOM"));
            liveSection.Add (statsCard);

            var foot = PanelStyle.HRow ();
            foot.style.marginTop = PanelStyle.S1;
            foot.Add (PanelStyle.SecondaryButton ("Setup Wizard", SetupWizardWindow.Open, "Change the server URL or App ID and test the connection."));
            var hint = PanelStyle.MutedText ("Hover a row for what it means.");
            hint.style.marginLeft = PanelStyle.S2;
            hint.style.alignSelf = Align.Center;
            foot.Add (hint);
            liveSection.Add (foot);
            scroll.Add (liveSection);

            // CreateGUI runs again on a skin change; the root keeps its scheduler, so start the refresh only once.
            if (ticker == null) ticker = rootVisualElement.schedule.Execute (Tick).Every (RefreshMs);
            Tick ();
        }

        void Tick () {
            if (bannerHost == null) return;
            if (builtForDark != PanelStyle.IsDark) {
                CreateGUI ();
                return;
            }
            double now = EditorApplication.timeSinceStartup;
            model.Update (Snapshot (), now);
            if (now - lastSample >= 1.0) {
                lastSample = now;
                model.Sample ();
            }
            Draw ();
        }

        DiagnosticsSnapshot Snapshot () {
            var s = new DiagnosticsSnapshot { IsPlaying = EditorApplication.isPlaying, PlayerId = 0, Ping = -1, LastRoundTrip = -1 };
            if (!s.IsPlaying) return s;

            var room = SyncVerseRoom.Current ?? lastRoom;
            if (room != null) {
                lastRoom = room;
                s.HasRoom = true;
                s.RoomState = room.State;
                s.RoomName = room.Info?.Name;
                s.RoomId = room.Info?.Id;
                s.RoomServer = room.Info?.Server;
                s.MaxPlayers = room.Info != null ? room.Info.MaxPlayers : 0;
                s.PlayerId = room.LocalPlayer != null ? room.LocalPlayer.Id : 0;
                s.NickName = room.LocalPlayer?.NickName;
                s.MasterClientId = room.MasterClient != null ? room.MasterClient.Id : 0;
                s.MasterClientName = room.MasterClient?.NickName;
                s.IsMasterClient = room.IsMasterClient;
                s.PlayerCount = room.PlayerCount;
                s.Ping = room.Ping;
                s.LastRoundTrip = room.LastRoundTrip;
                s.FramesIn = room.Traffic.FramesIn;
                s.FramesOut = room.Traffic.FramesOut;
                s.BytesIn = room.Traffic.BytesIn;
                s.BytesOut = room.Traffic.BytesOut;
                s.ReplayedOnJoin = room.Traffic.ReplayedOnJoin;
                s.ViewCount = room.Views.Count;
                s.Transport = room.Transport.ToString ();
                s.Kicked = room.LastError == RoomErrorCode.Kicked || room.KickedByMaster;
                s.KickedByMaster = room.KickedByMaster;
                s.KickMessage = room.LastErrorMessage;
                var refusal = room.LastConnectError;
                s.HasConnectError = refusal != null;
                if (refusal != null) {
                    s.ConnectErrorCode = refusal.Code;
                    s.ConnectErrorMessage = refusal.Message;
                }
            }

            var master = SyncVerseMaster.Latest;
            if (master != null) {
                s.HasMaster = true;
                s.MasterConnected = master.IsConnected;
                s.MasterConnecting = master.IsConnecting;
                s.MasterWasConnected = master.WasConnected;
                s.MasterConnectingSeconds = master.IsConnecting ? Time.realtimeSinceStartup - master.AttemptStartedAt : 0;
                s.MasterUrl = master.Url;
                s.LobbyRoomCount = master.Rooms != null ? master.Rooms.Count : 0;
                var err = master.LastError;
                s.HasMasterError = err != null;
                if (err != null) {
                    s.MasterErrorCode = err.Code;
                    s.MasterErrorMessage = err.Message;
                }
            }
            return s;
        }

        void Draw () {
            var state = model.State;
            if (state.Kind != shownKind || state.Title != shownTitle || state.Message != shownMessage) {
                shownKind = state.Kind;
                shownTitle = state.Title;
                shownMessage = state.Message;
                bannerHost.Clear ();
                bannerHost.Add (PanelStyle.StateBanner (state, () => Run (state.Action)));
            }

            bool live = model.Rows.Count > 0;
            liveSection.style.display = live ? DisplayStyle.Flex : DisplayStyle.None;
            if (!live) return;

            while (statRows.Count < model.Rows.Count) {
                var row = new PanelStyle.StatRow ();
                statRows.Add (row);
                statsCard.Add (row);
            }
            for (int i = 0; i < statRows.Count; i++) {
                bool used = i < model.Rows.Count;
                statRows[i].style.display = used ? DisplayStyle.Flex : DisplayStyle.None;
                if (used) statRows[i].Set (model.Rows[i]);
            }

            inBars.Set (model.InHistory, DiagnosticsModel.FormatRate (model.InPerSecond));
            outBars.Set (model.OutHistory, DiagnosticsModel.FormatRate (model.OutPerSecond));
            int ping = model.PingHistory.Count > 0 ? (int) model.PingHistory[model.PingHistory.Count - 1] : -1;
            pingBars.Set (model.PingHistory, ping > 0 ? ping + " ms" : "-");
        }

        static void Run (PanelAction action) {
            switch (action) {
                case PanelAction.OpenWizard:
                    SetupWizardWindow.Open ();
                    break;
                case PanelAction.EnterPlayMode:
                    EditorApplication.isPlaying = true;
                    break;
                case PanelAction.OpenSampleScene:
                    SampleScenes.Open (SampleScenes.FindScene (SetupWizardWindow.QuickstartSample));
                    break;
            }
        }
    }
}
