# Changelog

## 0.3.0

Additive; still wire protocol 2 and compatible with servers that do not know the new message.

- Voice grants for SyncVerse Voice Pro: `SyncVerseRoom.RequestVoiceGrant (Action<string> onResult, float timeoutSeconds = 3)` sends `VoiceGrantRequest` (0x0A) and returns the node-signed grant from `VoiceGrantResponse` (0x13), or null when the server issues none (`VoiceGrantStatus.Unavailable`, an older server answering `ErrorEvent(InvalidMessage)`, not joined, disconnect, timeout). The voice token endpoint takes the grant instead of the room ticket, so the voice player id comes from signed data.
- New message classes `VoiceGrantRequest` / `VoiceGrantResponse`, enum `VoiceGrantStatus`; golden vectors and `CONTRACT.md` updated.

## 0.2.1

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
