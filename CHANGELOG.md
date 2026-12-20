# Changelog

## 0.5.1

Editor only; runtime API and wire protocol unchanged (still protocol 2).

- **Setup Wizard** (Window > SyncVerse > Setup Wizard; opens by itself once per project on first import): choose
  self-hosted or SyncVerse Cloud, enter the server URL or App ID, test the connection, add the sample scene. Each step
  shows DONE / NEXT / an error with its fix. Replaces the old Cloud Setup window; its menu (SyncVerse > Cloud Setup) is deprecated and now opens the wizard.
- **Diagnostics** (Window > SyncVerse > Diagnostics): live in Play Mode. Connection state, room, player id, master
  client, ping, messages in/out per second, bandwidth, buffered log, network objects and transport, with 15 s bar
  charts. Empty and error states say what to do (start the server, open the wizard, press Play), never a stack trace.
- **Quickstart** sample: one component that connects, finds or creates the room "quickstart", sends a buffered Hello
  RPC and updates a "beat" player property; its on-screen overlay shows each step.
- One look for every SyncVerse window: header with the SyncVerse mark and package version, light and dark skin colours,
  tooltips on every row. The kit (`PanelStyle`, `PanelKit`, `SampleScenes`, `WizardProfile`) is internal; SyncVerse
  Voice and SyncVerse Chat use it through `InternalsVisibleTo` and add their own wizard page and diagnostics window.
- Read-only internal hooks for the panels: `SyncVerseRoom.Traffic` (frame and byte counters), `SyncVerseMaster`
  connection timing.
- EditMode tests for the wizard steps, the diagnostics view-model and the empty/error state selection.

## 0.5.0

Additive; still wire protocol 2. `pingRtt` needs syncverse-server 0.4.0+ (feature-detected); the datagram side channel needs a server that advertises it, and native WebRTC additionally needs `com.unity.webrtc` 3.0+ (Unity 6) plus `SyncVerseSettings.NativeWebRtc`. Everything else stays on the WebSocket as before.

- Server feature `pingRtt` (syncverse-server 0.5.0, main ff0f890): `PingRequest` may carry the last round trip as a trailing u16 (`PingRequest.LastRttMs`, -1 when absent). `SyncVerseMaster.ConnectToRoom` sets `SyncVerseRoom.SendRttInPings` when the Welcome lists `pingRtt`, so the relay knows each player's latency. Servers without it get the old frame.
- `CONTRACT.md` and golden vectors synced with syncverse-server main (latest-wins Unreliable, BufferLimit still relays, `pingRtt`, `telemetry`, per-view rate cap; vector `Ping.LastRtt`).
- Datagram side channel: a first bind that fails (no answer, timeout, every channel failing) is tried once more after 2 s with a fresh bind, WebRTC first again (`DatagramLink.FirstRetrySeconds`). Unavailable, a refused bind and no transport in common stay final. Before, one lost bind kept the room on the WebSocket for the whole session.
- Native WebRTC side channel (Android, iOS, Windows, macOS, Linux, editor), opt-in: install `com.unity.webrtc` 3.0+ (Unity 6; it supports all of those platforms) and turn on `SyncVerseSettings.NativeWebRtc` (or `SyncVerseRoom.NativeWebRtcByDefault`). The room then opens the same unordered, no-retransmit data channel as the browser SDKs (offer to `POST <room origin>/rtc?bind=<token>`, full answer, no trickle) and falls back to the WebSocket on any failure. Without the package the SDK compiles as before (the `SYNCVERSE_WEBRTC` version define is unset) and state stays on the WebSocket. Native players have no WebTransport. `NativeWebRtcDatagramConnector.IceServers` sets ICE servers (default none). `Tools~/compile-check.sh` compiles it against the package when `WEBRTC_PKG` points at an unpacked copy.

## 0.4.0

Additive; still wire protocol 2. Kick and SetMasterClient need a server with those features (syncverse-server main from 811787f, `SERVER_VERSION` 0.3.0); check `SyncVerseMaster.HasFeature`. The datagram side channel needs a server that advertises it and otherwise stays on the WebSocket.

- `SyncVerseRoom.KickPlayer (Player, byte reason = 0)` (master client only, `KickPlayer` 0x0B). The kicked client gets `OnKickedByMaster (kicker, reason, rejoinBlockedSeconds)` from `KickedEvent` (0x2B) and the server closes it (4009, `Protocol.CloseKickedByMaster`); its rejoin to that room answers `JoinAsPlayerResponseStatus.Kicked` (5) until the block runs out.
- `SyncVerseRoom.SetMasterClient (Player)` (master client only, `SetMasterClient` 0x0C): hands the master role over; `OnMasterClientChanged` fires everywhere.
- `SyncVerseMaster.Features` / `HasFeature ("kickPlayer")`: the server's additive features from the Welcome (`idleEvict`, `kickPlayer`, `setMasterClient`).
- `Protocol.CloseIdle` (4008): the server now closes a room socket that pinged before and then sent nothing for 10 s (frozen tab, closed lid). Keep `PingInterval` above 0 (default 2 s). A hidden WebGL tab whose loop stops is evicted too; reconnect when the page is visible again.
- `CONTRACT.md` and the golden vectors synced with the server (also picks up the `MAX_BACKPRESSURE` lines).

- Fast path for WebGL (pilot, still protocol 2): after joining, the room asks the server for a datagram side channel (`DatagramBindRequest` 0x0D → `DatagramBindResponse` 0x14, CONTRACT §2.13) and sends `Unreliable` view state over a **WebRTC data channel** (tried first) or **WebTransport** datagrams, whichever the server advertises in the new trailing `transports` byte and the browser supports (`serverCertificateHashes` when the server sends a `certHash`). Frames larger than `maxDatagramSize`, all reliable traffic and every failure stay on the WebSocket; a closed channel is rebound with backoff (1 s … 30 s, 8 tries). Servers without the side channel, the editor and non-WebGL players simply stay on the WebSocket.
- `SyncVerseSettings.UseDatagrams` (default on; also in SyncVerse > Cloud Setup) and `SyncVerseRoom.UseDatagrams`. Read-outs: `SyncVerseRoom.Transport`, `TransportReason`, `OnTransportChanged`, `DatagramStats`, and the `SyncVerseTransportReadout` debug overlay component.
- New message classes `DatagramBindRequest` / `DatagramBindResponse`, enums `DatagramBindStatus`, `DatagramTransport`; golden vectors and `CONTRACT.md` synced with the server.

- `SyncVerseSettings.DefaultCloudUrl` is now `wss://realtime.syncverse.online` (was `wss://syncverse.aqaddoura.com`, which keeps serving `/master` and `/rooms/` for shipped builds, no redirect). Website links point at https://syncverse.online.

## 0.3.0

The first release after 0.2.0: 0.2.1 below was prepared but never released (no `v0.2.1` tag), so its changes ship in
0.3.0. Tag `v0.3.0` is `5c55ebd`.

Additive; still wire protocol 2 and compatible with servers that do not know the new message.

- Voice grants for SyncVerse Voice Pro: `SyncVerseRoom.RequestVoiceGrant (Action<string> onResult, float timeoutSeconds = 3)` sends `VoiceGrantRequest` (0x0A) and returns the node-signed grant from `VoiceGrantResponse` (0x13), or null when the server issues none (`VoiceGrantStatus.Unavailable`, an older server answering `ErrorEvent(InvalidMessage)`, not joined, disconnect, timeout). The voice token endpoint takes the grant instead of the room ticket, so the voice player id comes from signed data.
- New message classes `VoiceGrantRequest` / `VoiceGrantResponse`, enum `VoiceGrantStatus`; golden vectors and `CONTRACT.md` updated.

## 0.2.1 (not released; included in 0.3.0)

- `SyncVerseSettings.DefaultCloudUrl` is now the hosted test server, `wss://syncverse.aqaddoura.com` (it was the placeholder `wss://connect.syncverse.example`). New settings assets and `ConnectCloud` without a URL use it. Existing assets keep their stored `CloudUrl`.
- README: "Try the hosted test server" quickstart.

## 0.2.0

First public release of the SyncVerse Unity package. Speaks wire protocol 2 (see `CONTRACT.md`).

- Rooms and lobby: create, join by name or id, join random, live room list, room / public / player properties, master client handover.
- Networked objects: `SyncVerseView`, `Instantiate` / `Destroy` from `Resources`, scene views, ownership modes Fixed / Takeover / Request.
- State sync: `SyncTransform`, `SyncTransformAdvanced` (snapshot interpolation on a shared server clock), `SyncAnimator`, `SyncRigidbody`.
- RPCs with `[SyncRPC]`: Others / All / MasterClient / Player, buffered and last-buffered RPCs replayed to late joiners.
- SyncVerse Cloud: `SyncVerseSettings` asset, `ConnectCloud (appId, token)`, access tokens (`AuthToken`, `TokenProvider`), room tickets, typed refusal reasons (`OnConnectRejected`) read from the server's `/check` endpoint, `OnKicked`.
- Editor: **SyncVerse > Cloud Setup** window (create settings, paste App ID, test connection).
- Platforms: Windows, macOS, Linux, Android, iOS and WebGL through the embedded SimpleWebTransport 2.2.2.
