# Changelog

## 0.2.0

First public release of the SyncVerse Unity package. Speaks wire protocol 2 (see `CONTRACT.md`).

- Rooms and lobby: create, join by name or id, join random, live room list, room / public / player properties, master client handover.
- Networked objects: `SyncVerseView`, `Instantiate` / `Destroy` from `Resources`, scene views, ownership modes Fixed / Takeover / Request.
- State sync: `SyncTransform`, `SyncTransformAdvanced` (snapshot interpolation on a shared server clock), `SyncAnimator`, `SyncRigidbody`.
- RPCs with `[SyncRPC]`: Others / All / MasterClient / Player, buffered and last-buffered RPCs replayed to late joiners.
- SyncVerse Cloud: `SyncVerseSettings` asset, `ConnectCloud (appId, token)`, access tokens (`AuthToken`, `TokenProvider`), room tickets, typed refusal reasons (`OnConnectRejected`) read from the server's `/check` endpoint, `OnKicked`.
- Editor: **SyncVerse > Cloud Setup** window (create settings, paste App ID, test connection).
- Platforms: Windows, macOS, Linux, Android, iOS and WebGL through the embedded SimpleWebTransport 2.2.2.
