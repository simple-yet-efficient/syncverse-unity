# SyncVerse Wire Contract — protocol 2

What goes over the socket between the server ([syncverse-server](https://github.com/simple-yet-efficient/syncverse-server), TypeScript / uWebSockets.js) and the Unity SDK ([syncverse-unity](https://github.com/simple-yet-efficient/syncverse-unity), SimpleWebTransport).

**Two identical copies exist:** `syncverse-server/CONTRACT.md` and `syncverse-unity/CONTRACT.md`. Any protocol change updates both copies, both codebases, and the golden vectors (`syncverse-server/test/vectors/rooms.json`, copied to `syncverse-unity/Tests/Editor/rooms.json`) in the same change. The master server announces `protocol` in its first frame; the client refuses a mismatch. Bump `PROTOCOL_VERSION` / `Protocol.Version` on incompatible changes.

Source of truth in code: `src/roomMessages/*.ts`, `src/masterMessages/*.ts` (server) and `Runtime/{Core,Master,Room}/*.cs` (syncverse-unity). If code and this file disagree, fix one of them.

---

## 0. Transport basics

| Item | Value |
|---|---|
| Transport | WebSocket, `ws://`. TLS is a reverse-proxy concern (`wss://` in `PUBLIC_URL`). |
| Master endpoint | `<PUBLIC_URL>/master` |
| Room endpoint | `<PUBLIC_URL>/rooms/<roomId>` — handed out verbatim in `RoomInfo.server` |
| Frame limit | `MAX_PAYLOAD`, default 64 KiB. uWS closes the socket on a bigger frame. Client `Protocol.MaxFrameSize` matches the default. |
| Send queue | Rooms: `MAX_BACKPRESSURE`, default 4 MiB queued per socket. A socket above it is closed by the server (abnormal close, no `ErrorEvent`); the client rejoins and gets the replay again. Before this, uWS silently dropped frames above 64 KiB queued and kept the socket open. |
| Frame kind | **Everything is a binary frame**, master JSON included. The WebGL transport ignores text frames. |
| Idle / pings | Server: `idleTimeout = 0`. Since server 0.6.0 the rooms server sends a WebSocket-level ping to every joined socket each `RTT_PING_MS` (default 2 s, 0 = off) and measures the pong for server-side RTT (§2.16); clients need do nothing, browsers and SimpleWebTransport answer pings themselves. Rooms: a socket that has sent at least one `PingRequest` and then nothing at all (no ping, no frame) for `ROOM_IDLE_EVICT_MS` (default 20 s since server 0.3.1, 10 s on 0.3.0; 0 = off) is closed with **4008** `idle` (§2.6). Sockets that never pinged are never evicted. |
| Compression | Disabled (frames are tiny; SimpleWebTransport never negotiates it). |
| Query params | `/master?appId=&token=&protocol=` and `/rooms/<id>?ticket=`. Query strings because WebGL cannot set headers. Self-hosted servers ignore `appId`/`token`/`protocol`; `ticket` is required only by servers in node mode (cloud). |
| Integers | Little-endian. |
| Strings | UTF-8, prefixed by a **u16 byte length**. |
| Floats | IEEE-754 single (f32), little-endian. |
| Dictionaries | `StringDictionary` (§2.10). Deltas use an empty-string value to mean "delete". |
| Datagrams | Optional side channels for `Unreliable` frames (§2.13): WebRTC data channel (`WEBRTC_PORT`) and WebTransport pilot (`WEBTRANSPORT_PORT`). Off unless the server sets one; the room WebSocket is always the primary connection. |

Two encodings:

* **Master** channel: JSON text inside binary frames. Low frequency.
* **Rooms** channel: hand-rolled binary, 4-byte header. High frequency.

---

## 1. Master channel (`/master`) — JSON

### 1.1 Handshake

Right after the socket opens, the server sends:

```json
{ "type": 48, "protocol": 2, "serverVersion": "0.6.0", "features": ["idleEvict", "kickPlayer", "setMasterClient", "pingRtt", "telemetry", "resume", "token", "rtt"] }
```

`type` 48 = `Welcome` (0x30). The client compares `protocol` with its own `Protocol.Version` and disconnects on mismatch (`OnConnectFailed`). The client only reports "connected" after this frame. Cloud servers add `"region": "eu"`.

`features` (server 0.3.0+) lists additive rooms-channel features, so clients can feature-detect without a protocol bump. Absent = none of them. Current values: `idleEvict` (close 4008 on silence after pinging), `kickPlayer` (`KickPlayer` 0x0b / `KickedEvent` 0x2b / close 4009 / join status `Kicked`), `setMasterClient` (`SetMasterClient` 0x0c), `pingRtt` (server 0.4.0: `PingRequest` may carry a trailing `u16 lastRttMs`, §2.6), `telemetry` (server 0.4.0, only when the server has `TELEMETRY_DIR`: `POST /telemetry` net-stat beacons, §1.7), and since server 0.6.0, each only when configured on: `resume` (seat hold and resume, §2.14; `RESUME_WINDOW_MS` > 0), `token` (server-held tokens, §2.15; `MAX_TOKENS_PER_ROOM` > 0), `rtt` (server-measured RTT per player, §2.16; `RTT_PING_MS` and `RTT_BROADCAST_MS` > 0). The same list for the node that hosts the room comes back in the `JoinAsPlayerResponse` trailer (§2.7); when they differ (cloud), the join response wins. A client uses a feature only after it sees its string. Older servers answer an unknown request with `ErrorEvent(InvalidMessage, "Unknown message type N")` and keep the socket.

**Refused connections.** Refusals happen **before** the WebSocket exists: the upgrade is answered with an HTTP error, so a refused client costs the server nothing.

```
HTTP/1.1 429 Too Many Requests
Content-Type: application/json
Access-Control-Allow-Origin: *
X-SyncVerse-Error: 4

{ "ok": false, "code": 4, "message": "Project connection limit (CCU) reached" }
```

`ConnectErrorCode` → HTTP status: 1 InvalidAppId 401, 2 TokenRequired 401, 3 InvalidToken 401, 4 QuotaExceeded 429, 5 OriginNotAllowed 403, 6 ProjectPaused 403, 7 RateLimited 429, 8 ProtocolMismatch 426, 9 ServiceUnavailable 503, 10 InvalidTicket 401 (rooms), 11 RoomNotFound 404 (rooms). 0 Unknown is only used in the `ok: true` body.

Browsers and SimpleWebTransport do not expose the status or body of a failed upgrade, so the SDK only sees "connection failed". It then asks for the reason, once, with a plain GET to the same URL plus `/check` (scheme `ws`→`http`, `wss`→`https`, same query):

* `GET <base>/master/check?appId=..&token=..&protocol=2`
* `GET <base>/rooms/<roomId>/check?ticket=..`

The check runs the same decision as the upgrade without opening a socket, taking a CCU slot or creating a room, and answers `200 {"ok":true,"code":0,"message":"ok"}` or the refusal above (CORS `*`, so WebGL builds can call it). Successful connects never call it. If the check says ok (the condition changed, or the failure was network-level), the SDK reports a generic connection failure.

### 1.2 Request / response

* Every client frame is one JSON object with an integer `type` and an integer `reqId`.
* The server answers every client frame with exactly one JSON object carrying the same `reqId`. Unknown or unparseable input → `{ "type": 0, "reqId": <echoed if present> }`.
* Lobby **events** (§1.6) have no `reqId` and can arrive at any time while subscribed.
* Responses may arrive out of order relative to other request kinds; the client matches by `reqId`.

### 1.3 Type ids (`MasterMessageType`)

| Name | Value | Dir |
|---|---|---|
| Unknown | 0 | S→C |
| CreateRoomRequest | 1 | C→S |
| GetRoomDataRequest | 2 | C→S |
| ListRoomsRequest | 3 | C→S |
| JoinLobbyRequest | 4 | C→S |
| LeaveLobbyRequest | 5 | C→S |
| JoinRandomRoomRequest | 6 | C→S |
| CreateRoomResponse | 17 (0x11) | S→C |
| GetRoomDataResponse | 18 | S→C |
| ListRoomsResponse | 19 | S→C |
| JoinLobbyResponse | 20 | S→C |
| LeaveLobbyResponse | 21 | S→C |
| JoinRandomRoomResponse | 22 | S→C |
| RoomCreatedEvent | 33 (0x21) | S→C lobby |
| RoomDestroyedEvent | 34 | S→C lobby |
| RoomModifiedEvent | 35 | S→C lobby |
| Welcome | 48 (0x30) | S→C once |

Requests are `0x00+n`, responses `0x10+n`, events `0x20+n`; request `n` pairs with response `n`.

### 1.4 `RoomInfo` (JSON)

```json
{
  "id": "room-Ab3dEf9h",
  "name": "my room",
  "players": 2,
  "maxPlayers": 8,
  "server": "ws://localhost:9000/rooms/room-Ab3dEf9h",
  "isVisible": true,
  "isOpen": true,
  "publicProps": { "map": "arena" },
  "region": "eu",
  "ticket": "eyJ2IjoxLC...Zg.MEUCIQ..."
}
```

* `id`: `"room-"` + 12 base64url chars (9 random bytes; globally unique in practice).
* `region`: only from cloud servers.
* `ticket`: only in responses to one client (`CreateRoom`, `GetRoomData`, `JoinRandomRoom`, and `DuplicatedNameError`'s `room`), never in `ListRooms` or lobby events, and only from servers that issue tickets (cloud). The client connects to `server + "?ticket=" + urlencode(ticket)`. Tickets expire after 30 s; fetch the room again (`GetRoomData`) to get a fresh one.
* `players`: live count from the rooms server (viewers who never joined are not counted).
* `server`: `<PUBLIC_URL>/rooms/<id>`, using the least-loaded rooms server (one today).
* `isVisible`: listed in the lobby / `ListRooms` / `JoinRandomRoom`. `isOpen`: accepts joins.
* `publicProps`: master-client-settable, mirrored to the lobby.

### 1.5 Requests and responses

**CreateRoom**

```json
// C→S
{ "type": 1, "reqId": 7, "roomName": "my room", "maxPlayers": 8, "isVisible": true, "isOpen": true, "publicProps": { "map": "arena" } }
// S→C
{ "type": 17, "reqId": 7, "status": 0, "room": { ...RoomInfo } }
```

`status` (`CreateRoomResponseStatus`): 0 Success, 1 UnknownError (unused), 2 DuplicatedNameError (`room` = the existing room), 3 NoRoomsServer, 4 ServerFull (`MAX_ROOMS`), 5 InvalidName (empty / whitespace / > 64 chars), 6 RoomLimit (project's concurrent-room limit, cloud), 7 NotAllowed (token restricted to another room). `maxPlayers` is additionally clamped by the project plan's room size in the cloud. `roomName` is trimmed. `maxPlayers` missing or ≤ 0 → 32; always clamped to `MAX_PLAYERS_PER_ROOM`. `publicProps` values that are not strings are dropped. The room is joinable when the response arrives (self-host: it already exists on the rooms server; cloud: the node creates it when the first ticket holder connects) and is already announced to the lobby.

**GetRoomData** — by id or name (id wins when both are present).

```json
{ "type": 2, "reqId": 8, "roomId": "room-Ab3dEf9h" }        // or "roomName": "my room"
{ "type": 18, "reqId": 8, "status": 0, "room": { ...RoomInfo } }   // status 1 NotFound, 2 NotAllowed → no "room"
```

Hidden rooms are still found by id or name.

**ListRooms** — visible rooms only.

```json
{ "type": 3, "reqId": 9 }
{ "type": 19, "reqId": 9, "rooms": [ ...RoomInfo ] }
```

**JoinLobby / LeaveLobby**

```json
{ "type": 4, "reqId": 10 }  →  { "type": 20, "reqId": 10, "status": 0 }   // 0 Success, 1 UnknownError, 2 AlreadyJoinedError
{ "type": 5, "reqId": 11 }  →  { "type": 21, "reqId": 11, "status": 0 }   // 0 Success, 1 UnknownError, 2 NotJoinedError
```

**JoinRandomRoom** — a random room that is visible, open and not full.

```json
{ "type": 6, "reqId": 12 }
{ "type": 22, "reqId": 12, "status": 0, "room": { ...RoomInfo } }   // status 1 NoRoomAvailable, 2 NotAllowed (token restricted to one room)
```

### 1.6 Lobby events (subscribers of topic `"lobby"`)

```json
{ "type": 33, "room": { ...RoomInfo } }    // RoomCreatedEvent
{ "type": 35, "room": { ...RoomInfo } }    // RoomModifiedEvent: players, publicProps, isOpen changed
{ "type": 34, "roomId": "room-Ab3dEf9h" }  // RoomDestroyedEvent
```

`RoomCreatedEvent` is sent when the room is created (placed), before anyone joins, by every master of the project (cloud: every gateway). Visibility rules: only visible rooms generate events. A room turning invisible sends `RoomDestroyedEvent`; turning visible again sends `RoomCreatedEvent`. The client's `SyncVerseMaster.JoinLobby` first issues `ListRooms` to seed its cache, then keeps it current from these events.

---


### 1.7 Telemetry beacons (feature `telemetry`, server 0.4.0)

`POST /telemetry` on the server's HTTP base (same host as `/master`), body JSON (sent as `text/plain` by
`navigator.sendBeacon`, at most 8 KiB, about one per 30 s per client; more than one per 5 s per address gets 429):

```json
{ "game": "flaming-potato", "sdk": "js", "sdkVersion": "0.3.0", "device": "mobile",
  "stats": { "fps": 57, "sendHz": 19.6, "ping": { "p50": 92, "p95": 240, "max": 610 }, "gaps250": 3 } }
```

`game` (required, `[\w .:/@+-]{1,64}`), `sdk`, `sdkVersion`, `device` and `stats` (numbers, one level of nesting, at
most 64 keys) are kept; everything else is dropped, and the server never stores a player id, name, props or address.
It adds the time and the country from `CF-IPCountry` / `X-Country-Code` (when `TRUST_PROXY`), and appends one line to
`<TELEMETRY_DIR>/telemetry-YYYY-MM-DD.jsonl`. Answers: 204 stored, 400 unusable body, 413 too large, 429 rate limited.
CORS allows any origin.

## 2. Rooms channel (`/rooms/:roomId`) — binary

### 2.1 Upgrade

Self-hosted (`MODE=all`): the rooms server only upgrades if the room exists on it and is not destroyed; otherwise HTTP `404` with the refusal body (code 11 RoomNotFound).

Cloud nodes (`MODE=node`) require `?ticket=`: an Ed25519-signed token minted by the gateway (`base64url(JSON claims).base64url(signature)`), naming this room id and node, valid 30 s. The node creates the room from the ticket's claims if it does not host it yet; a node that is draining, full or at socket capacity refuses that creation with HTTP 503 (code 9 ServiceUnavailable) and gives the room name back immediately (lobby gets `RoomDestroyedEvent`), so the client can simply create the room again and land on another node. Joining a room the node already hosts is never refused for capacity. A missing / expired / forged ticket is refused before the upgrade with HTTP 401 (code 10 InvalidTicket), a full project quota with 429 (code 4 QuotaExceeded); see §1.1 "Refused connections" and `GET /rooms/<id>/check`.

**Resume sockets** (feature `resume`, §2.14): `<RoomInfo.server>?resume=1` with **no** ticket (the original ticket has long expired) upgrades only while the room is live on this node (else HTTP 404, code 11), takes no CCU slot and receives nothing until it presents a valid `ResumeRequest`. The credential travels inside that binary frame, never in the URL, so proxies and access logs never see it.

### 2.2 Connection states

```
open ──► Viewer ──JoinAsPlayerRequest──► Player ──LeaveRequest / close──► gone
                                            │  ▲
                        drop (Resume flag)  ▼  │ ResumeRequest on a ?resume=1 socket
                                          Held ──window over──► gone
```

* **Viewer**: socket open, not a player. Receives every relayed frame and event. May send only `JoinAsPlayerRequest`; anything else gets `ErrorEvent(NotJoined)` and is dropped. Not counted in `players`, cannot affect the room.
* **Player**: has a u16 id ≥ 1, counted, may own views, send RPCs, etc.
* **Held** (server 0.6.0, §2.14): a player whose socket dropped without `LeaveRequest` and who joined with `JoinFlags.Resume`. Keeps id, master role, views, buffered entries and tokens for `RESUME_WINDOW_MS`; others see `PlayerConnectionEvent(Suspended)`, not `PlayerLeftEvent`.

### 2.3 What the server sends on open

Before the client sends anything:

1. `PlayerJoinedEvent` for every current player, in join order (id, name, props).
2. The room's **buffered log** (§2.9), in order: `Instantiate` frames and buffered RPC frames, byte-exact as originally received except that header `ownerId` reflects the **current** owner after transfers.
3. The **last state frame** (`Unreliable` or `Reliable`) of every view that ever sent one, so idle objects show their current pose instead of their spawn pose. Cached per view id; replaced by each newer frame, dropped on `Destroy` and when the owner leaves, header `ownerId` rewritten on transfer. Scene views are included.

4. (server 0.6.0, feature `token`) one `TokenEvent(kind State)` per server-held token (§2.15).

This is the late-join state sync. A client must handle these before it has an id. The Unity client instantiates remote objects, executes buffered RPCs and applies state while still a viewer.

### 2.4 Header

```
0   u16  type       RoomMessageType
2   u16  ownerId    player id of the sender / subject (0 in JoinAsPlayerRequest and ErrorEvent)
4   ...  body
```

View messages (`0x31..0x37`):

```
0   u16  type
2   u16  ownerId
4   u32  viewId
8   ...  payload
```

### 2.5 Type ids (`RoomMessageType`)

| Name | Value | Dir | Body |
|---|---|---|---|
| JoinAsPlayerRequest | 0x01 | C→S | `string name`, `StringDictionary props`, then optionally `u8 joinFlags` (server 0.6.0; `JoinFlags` bits, send only to servers that advertise the feature) |
| UpdateMyProps | 0x02 | C→S | `StringDictionary delta` |
| LeaveRequest | 0x03 | C→S | — |
| SetRoomPublicProps | 0x04 | C→S | `StringDictionary delta` (master only) |
| SetRoomProps | 0x05 | C→S | `StringDictionary delta` (master only) |
| TransferOwnership | 0x06 | C→S | `u32 viewId, u16 newOwnerId` |
| RequestOwnership | 0x07 | C→S | `u32 viewId` |
| SetRoomOptions | 0x08 | C→S | `u8 isOpen, u8 isVisible` (master only) |
| PingRequest (server: `Ping`) | 0x09 | C→S | `u32 clientTime` (opaque; allowed before joining, `ownerId` not checked), then optionally `u16 lastRttMs` (only when Welcome lists `pingRtt`) |
| VoiceGrantRequest | 0x0a | C→S | `u32 requestId` (opaque, echoed). Joined players only. Additive (protocol stays 2) |
| KickPlayer | 0x0b | C→S | `u16 targetPlayerId, u8 reason` (master only; `reason` opaque, 0 = none). Additive, feature `kickPlayer` |
| SetMasterClient | 0x0c | C→S | `u16 newMasterId` (master only). Additive, feature `setMasterClient` |
| DatagramBindRequest | 0x0d | C→S | `u32 requestId` (opaque, echoed). Joined players only. Additive (protocol stays 2), §2.13. |
| ResumeRequest | 0x0e | C→S | `string credential`; header `ownerId` = the player id to resume. Only as the first frame of a `?resume=1` socket. Feature `resume`, §2.14 |
| TokenSet | 0x0f | C→S | `u16 tokenId, u16 holderId, string holderKey, u32 deadline, u16 catchGraceMs, u16 maxExtendMs` (master only). Feature `token`, §2.15 |
| TokenPass | 0x10 | C→S | `u16 tokenId, string fromKey, u16 toPlayerId, string toKey`. Feature `token`, §2.15 |
| JoinAsPlayerResponse | 0x11 | S→C | `u16 status, u16 masterClientId, u8 isOpen, u8 isVisible, StringDictionary props, StringDictionary publicProps`, then on success only (server 0.6.0): `u8 n, n × string feature, string resumeCredential ("" = none), u16 resumeWindowMs (0 when no credential)` |
| PongResponse (server: `Pong`) | 0x12 | S→C | `u32 clientTime` (echoed), `u32 serverTime` (server's monotonic clock in ms, wraps every ~49 days, use differences only); `ownerId` = your id or 0 |
| VoiceGrantResponse | 0x13 | S→C (asker only) | `u32 requestId` (echoed), `u8 status` (0 Ok, 1 Unavailable), `string grant` ("" unless Ok); `ownerId` = your id |
| DatagramBindResponse | 0x14 | S→C (asker only) | `u32 requestId` (echoed), `u8 status` (0 Ok, 1 Unavailable), `string url`, `string token`, `u16 maxDatagramSize`, `string certHash` (base64 SHA-256 of the certificate DER, "" = CA-trusted), `u8 transports` (`DatagramTransport` bits the token works on); strings "", size 0 and transports 0 unless Ok; `ownerId` = your id |
| ResumeResponse | 0x15 | S→C (resumer only) | `u8 status, u16 masterClientId, u8 isOpen, u8 isVisible, StringDictionary props, StringDictionary publicProps, string credential, u16 resumeWindowMs`; `ownerId` = your id (0 unless Ok); props are full, not deltas; `credential` is the next one ("" unless Ok). §2.14 |
| PlayerJoinedEvent | 0x21 | S→C | `string name, StringDictionary props` |
| PlayerPropsUpdatedEvent | 0x22 | S→C | `StringDictionary delta` |
| PlayerLeftEvent | 0x23 | S→C | — |
| RoomPublicPropsUpdatedEvent | 0x24 | S→C | `StringDictionary delta` |
| RoomPropsUpdatedEvent | 0x25 | S→C | `StringDictionary delta` |
| MasterClientChangedEvent | 0x26 | S→C | — (`ownerId` = new master) |
| OwnershipChangedEvent | 0x27 | S→C | `u32 viewId, u16 previousOwnerId` (`ownerId` = new owner) |
| RoomOptionsChangedEvent | 0x28 | S→C | `u8 isOpen, u8 isVisible` |
| OwnershipRequestedEvent | 0x29 | S→C (owner only) | `u32 viewId` (`ownerId` = requester) |
| ErrorEvent | 0x2a | S→C | `u16 code, string message` |
| KickedEvent | 0x2b | S→C (kicked player only) | `u8 reason` (from `KickPlayer`), `u32 rejoinBlockedSeconds` (0 = may rejoin at once); `ownerId` = the master who kicked. Followed by close 4009 |
| PlayerConnectionEvent | 0x2c | S→C | `u8 state` (0 Suspended, 1 Resumed); `ownerId` = the player. §2.14 |
| TokenEvent | 0x2d | S→C | `u8 kind, u8 reason, u16 tokenId, u16 holderId, string holderKey, u16 fromId, string fromKey, u32 serverTime, u32 deadline`; `ownerId` = actor (0 for server-fired kinds). §2.15 |
| PlayerRttEvent | 0x2e | S→C (JoinFlags.Rtt only) | `u8 count, count × (u16 playerId, u16 rttMs)`; `ownerId` 0. §2.16 |
| Instantiate | 0x31 | C→S→C | view header + `u8 ownershipMode, string prefab, f32×3 position, f32×4 rotation (x y z w), u16 dataLen, data` |
| Destroy | 0x32 | C→S→C | view header, empty payload |
| Unreliable | 0x33 | C→S→C | view header + opaque payload |
| Reliable | 0x34 | C→S→C | view header + opaque payload |
| ReliableRPC | 0x35 | C→S→C | view header + RPC body (§2.8) |
| BufferedRPC | 0x36 | C→S→C | view header + RPC body |
| LastBufferedRPC | 0x37 | C→S→C | view header + RPC body |

Enums: `JoinAsPlayerResponseStatus` 0 Success, 1 UnknownError, 2 RoomFull, 3 RoomClosed, 4 AlreadyJoined, 5 Kicked (kicked from this room by its master and still blocked, §2.7). `OwnershipMode` 0 Fixed, 1 Takeover, 2 Request. `VoiceGrantStatus` 0 Ok, 1 Unavailable. `DatagramBindStatus` 0 Ok, 1 Unavailable. `DatagramTransport` (bit flags) 1 WebTransport, 2 WebRtc. `RoomErrorCode` 0 Unknown, 1 NotJoined, 2 NotMasterClient, 3 NotOwner, 4 InvalidMessage, 5 BufferLimit, 6 UnknownView, 7 OwnershipDenied, 8 InvalidTarget, 9 UnknownPlayer, (10, 11 reserved), 12 RateLimited, 13 Kicked.

Server 0.6.0: `JoinFlags` (bits) 1 Resume (hold my seat on a drop, issue a credential), 2 Rtt (send me `PlayerRttEvent`). `ResumeStatus` 0 Ok, 1 NotFound (no such seat, or the window ended), 2 Denied (wrong or used credential), 3 Unavailable (resume off). `PlayerConnectionState` 0 Suspended, 1 Resumed. `TokenEventKind` 0 State, 1 Set, 2 Pass, 3 Rejected, 4 Expired, 5 HolderGone, 6 Removed. `TokenRejectReason` 0 None, 1 UnknownToken, 2 NotArmed, 3 Expired, 4 NotHolder, 5 WrongKey, 6 UnknownTarget, 7 NotMaster, 8 TooManyTokens, 9 BadRequest. `TOKEN_HOLDER_MASTER` = 0xFFFF.

### 2.6 Validation and errors

The server never silently drops a rejected action and never disconnects for a rules violation. It answers the sender with `ErrorEvent(code, message)` and keeps the socket. The single exception: a frame that cannot be parsed (`RangeError` in the decoder) gets `ErrorEvent(InvalidMessage)` and then close code **4001** `malformed frame`.

Rules, in the order the server checks them:

0. `PingRequest` is answered immediately with `PongResponse` for anyone, joined or not. The Unity client sends one every `SyncVerseRoom.PingInterval` (default 2 s; `0` disables) and exposes the smoothed round trip as `SyncVerseRoom.Ping` (ms, `-1` until the first pong) plus `OnPingUpdated`.
1. `JoinAsPlayerRequest` is always accepted for processing (§2.7).
2. Any other frame from a viewer → `NotJoined`.
3. Header `ownerId` must equal the sender's player id → else `InvalidMessage`.
4. Per-message rules below.

Close codes: `1000` after `LeaveRequest`, `4000` when the room is destroyed under you (empty-room TTL or closed by the operator), `4001` malformed frame, `4002` kicked by the operator (preceded by `ErrorEvent(Kicked)`), `4008` idle (pinged before, then silent for `ROOM_IDLE_EVICT_MS`), `4009` kicked by the room's master client (preceded by `KickedEvent`). `4010` resume failed (a `?resume=1` socket that sent anything but `ResumeRequest`/`PingRequest`, sent nothing within `RESUME_HANDSHAKE_MS` (default 3 s), or was refused; the `ResumeResponse` before it says why), `4011` superseded (your seat was resumed on a newer socket). 4008 and 4009 run the normal leave path (§3): `PlayerLeftEvent`, view cleanup, a new master if the leaver was master. Any other close of a player who joined with `JoinFlags.Resume` (1006, a proxy timeout, a network switch) first holds the seat (§2.14); `LeaveRequest`, a clean close from the client (1000, or 1005: a close frame without a status), 4001, 4002, 4009 never do. Refusals never reach a socket (HTTP errors, §1.1).

Frame rate: when the server sets `MAX_FRAMES_PER_SEC`, frames beyond it within one second are dropped; the first dropped frame of each second is answered with `ErrorEvent(RateLimited)`. The socket stays open.

### 2.7 Per-message semantics

**JoinAsPlayerRequest** (`ownerId` must be 0). Server checks, in order: already joined → `AlreadyJoined`; kicked from this room by its master less than `KICK_BAN_MS` ago → `Kicked`; `!isOpen` → `RoomClosed`; `players >= maxPlayers` → `RoomFull`. On success: id = next counter (from 1), first player becomes master client, `JoinAsPlayerResponse` to the joiner with the room's current `props` / `publicProps` / flags / master id, `PlayerJoinedEvent` to everyone else, lobby `RoomModifiedEvent`. On failure `JoinAsPlayerResponse` has `ownerId = 0` and still carries the room state. Servers 0.6.0+ append the trailer on success only: the features of the node hosting the room, the resume credential (only when the request set `JoinFlags.Resume` and the node has `resume`; otherwise "") and the window in ms. Older SDKs ignore the trailing bytes; older servers ignore the trailing `joinFlags`.

**UpdateMyProps** — delta merged into the sender's props; `PlayerPropsUpdatedEvent(ownerId = sender, delta)` to everyone else. No echo.

**SetRoomProps / SetRoomPublicProps** — master client only (`NotMasterClient`). Delta merged; `RoomPropsUpdatedEvent` / `RoomPublicPropsUpdatedEvent` to everyone else with `ownerId` = master. Public props also push a lobby `RoomModifiedEvent`.

**SetRoomOptions** — master only. `RoomOptionsChangedEvent` to everyone else; lobby `RoomModifiedEvent` (or Created/Destroyed when visibility toggles).

**LeaveRequest** — server closes the socket with `1000`; the close path does the cleanup (§3).

**PingRequest** — answered immediately with `PongResponse` to the sender only, even before joining (`ownerId` in the pong = the sender's player id, 0 for viewers). `clientTime` is opaque to the server and echoed untouched. With feature `pingRtt` the client appends its last measured round trip as `u16 lastRttMs` (ms, clamped to 65535); the server records it per connection and in `syncverse_client_rtt_ms`, and answers exactly as without it. Servers before 0.4.0 ignore the extra bytes, but clients send them only to servers that advertise `pingRtt`; `serverTime` is the server's monotonic clock (`performance.now()`) in ms as u32. The Unity SDK smooths the round trip (`Ping = 0.7·old + 0.3·new`), ignores pongs that do not match the outstanding probe, and also keeps the raw `LastRoundTrip`.

**KickPlayer** — master client only (`NotMasterClient`, socket kept); unknown target → `UnknownPlayer`; the master itself → `InvalidTarget` (send `LeaveRequest`). The target gets `KickedEvent(ownerId = master, reason, rejoinBlockedSeconds)` and its socket is closed with **4009** `kicked by host`; the close path does the leave (`PlayerLeftEvent` to everyone else). For `KICK_BAN_MS` (default 10 min; 0 = no block) the room answers that client's `JoinAsPlayerRequest` with status `Kicked`; it may still open a socket and watch as a viewer. The ban matches the token identity (`sub`, cloud tokens) when the kicked player had one; otherwise it matches the **client address** (`X-Forwarded-For` first hop behind a proxy), so other players behind the same NAT (same Wi-Fi, carrier NAT) are refused for the same time, and a client on a new address (mobile data vs Wi-Fi) is not. Bans live in the room and end with it. Older servers answer `ErrorEvent(InvalidMessage)`.

**SetMasterClient** — master client only (`NotMasterClient`); unknown player → `UnknownPlayer`; a held seat (§2.14) → `InvalidTarget` ("Player N is reconnecting"); already the master → ignored. Otherwise the target becomes master client and **everyone, sender included,** gets `MasterClientChangedEvent(ownerId = new master)`. Scene views follow the master as usual. Older servers answer `ErrorEvent(InvalidMessage)`.

**VoiceGrantRequest** — joined players only (viewers get `NotJoined`; the header `ownerId` must be the sender's id). The server answers the sender with `VoiceGrantResponse`: status `Ok` and a signed grant when it has a voice-grant key (`VOICE_GRANT_PRIVATE_KEY`, a dedicated Ed25519 key pair), else `Unavailable` with an empty grant. Older servers answer `ErrorEvent(InvalidMessage, "Unknown message type 10")` and keep the socket, so clients treat that, `Unavailable` and a ~3 s timeout the same way: no grant. The grant is `vg1.` + base64url(JSON claims) + `.` + base64url(Ed25519 signature over everything before the last dot); claims `{v:1, pid, rid, nid, pl, nm, idn?, exp, jti}` with `pl`/`nm` the node-assigned player id and name, valid 30 s. Clients treat it as opaque and hand it to the voice service (SyncVerse Cloud: `POST /api/voice/token {appId, grant}`), which checks the signature, the expiry, single use of `jti` and that the player is still in the room. Request a new grant for every new token that is not a session renewal; never cache one.

**DatagramBindRequest** — joined players only (viewers get `NotJoined`). See §2.13. Older servers answer `ErrorEvent(InvalidMessage, "Unknown message type 13")`; clients treat that, `Unavailable` and a timeout the same way: stay on the WebSocket.

**Instantiate** — `viewCreator(viewId)` (high 16 bits) must equal the sender's id (`InvalidMessage`); the id must be new (`InvalidMessage`); when the buffered log is full the view is still registered and relayed, but not buffered for late joiners, and only the sender gets `BufferLimit` (server 0.3.1; 0.3.0 refused the view). Registers the view (owner = sender, `ownershipMode` from the payload), appends the frame to the log, relays to everyone else. Server-side the payload beyond `ownershipMode` is opaque; the Unity client uses `prefab` as a `Resources` path, applies `position`/`rotation`, and exposes `data` as `SyncVerseView.InstantiationData`.

**Destroy** — scene views cannot be destroyed (`OwnershipDenied`); unknown view → `UnknownView`; sender must be the owner or the master client (`NotOwner`). Unregisters the view, removes **every** log entry for that view (Instantiate and RPCs from anyone), relays to everyone else.

**Unreliable / Reliable** — sender must own the view (`NotOwner`; scene views → must be master client; unknown → `UnknownView`). `Reliable` is relayed to every other connection. `Unreliable` is **latest wins** per receiver (server 0.3.1): a receiver whose send queue holds at most `UNRELIABLE_QUEUE_BYTES` (default 8 KiB) gets the frame at once; above that, the relay keeps only the newest undelivered frame per view for that receiver and sends it when the socket drains. Frames are never modified, Unreliable frames of one view are never reordered, a queued Unreliable frame is discarded when a newer `Reliable` frame of the same view goes out (or the view is destroyed or changes owner), and the last frame of a view that stops moving is always delivered. (0.3.0 and older simply skipped receivers with any backpressure, which could lose a view's final state.) Server 0.4.0 also meters state frames per view (`VIEW_RATE_LIMIT`, token bucket `VIEW_RATE_HZ` 60 / `VIEW_RATE_BURST` 10): `count` (default) only counts frames over the rate in `syncverse_view_rate_exceeded_total`; `drop` holds back frames over the rate and relays only the newest of them once the bucket refills.

**TransferOwnership** — scene view → `OwnershipDenied`; unknown view → `UnknownView`; unknown target player → `UnknownPlayer`. Allowed when the sender is the current owner, **or** the master client, **or** the view's mode is `Takeover` and `newOwnerId` is the sender. No-op if the owner is unchanged. Otherwise the server rewrites the owner (view registry and the `ownerId` header of every log entry for the view) and broadcasts `OwnershipChangedEvent` to **everyone including the sender**.

**RequestOwnership** — scene view → `OwnershipDenied`; unknown → `UnknownView`; already the owner → ignored. Then by mode: `Fixed` → `OwnershipDenied`; `Takeover` → transfer to the requester immediately (same broadcast as above); `Request` → `OwnershipRequestedEvent(ownerId = requester, viewId)` to the **current owner only**, who may answer with `TransferOwnership`.

**RPCs** — see §2.8.

### 2.8 RPC body and arguments

```
8    u8    targets        0 Others, 1 All (server echoes to sender), 2 MasterClient, 3 Player
[9   u16   targetPlayerId]   only when targets == 3
     string method
     u8    argCount
     args: argCount × (u8 tag, payload)
```

Any player may call an RPC on any known view (instantiated or scene); unknown view → `UnknownView`. Buffered types (`BufferedRPC`, `LastBufferedRPC`) accept only targets `Others` or `All` (`InvalidTarget`) and are buffered while the log has room; when it is full the RPC is still relayed and only the sender gets `BufferLimit` (server 0.3.1; 0.3.0 dropped it). `Player` target with an unknown id → `UnknownPlayer`. `MasterClient` with no master (empty room) is dropped silently.

Argument tags (`RpcArgType`), payloads use the primitive encodings above:

| Tag | Type | Payload |
|---|---|---|
| 0 | Null | — |
| 1 | Byte | u8 |
| 2 | Bool | u8 |
| 3 | Short | i16 |
| 4 | Int | i32 |
| 5 | Long | i64 |
| 6 | Float | f32 |
| 7 | Double | f64 |
| 8 | String | u16 len + UTF-8 |
| 9 | Vector2 | 2×f32 |
| 10 | Vector3 | 3×f32 |
| 11 | Quaternion | 4×f32 (x y z w) |
| 12 | Color | 4×f32 (r g b a) |
| 13 | ByteArray | u16 len + bytes |
| 14 | IntArray | u16 count + i32… |
| 15 | FloatArray | u16 count + f32… |
| 16 | StringArray | u16 count + strings |
| 17 | UShort | u16 |

Enums are sent as Int (the receiver converts to the parameter's enum type). The server does not parse arguments.

Client mapping of `RpcTarget` → (message type, wire target, local execution):

| RpcTarget | Type | Wire target | Executes locally |
|---|---|---|---|
| All | ReliableRPC | Others | yes, immediately |
| Others | ReliableRPC | Others | no |
| MasterClient | ReliableRPC | MasterClient | only if you are the master (then nothing is sent) |
| AllViaServer | ReliableRPC | All | when the echo arrives |
| AllBuffered | BufferedRPC | Others | yes |
| OthersBuffered | BufferedRPC | Others | no |
| AllBufferedLast | LastBufferedRPC | Others | yes |
| OthersBufferedLast | LastBufferedRPC | Others | no |
| (Player p) | ReliableRPC | Player p | only if p is you (then nothing is sent) |

### 2.9 Buffered log

One ordered list per room. Entries: `{ ownerId, viewId, kind: instantiate | rpc, method?, frame }`. Replayed in full to every new connection on open (§2.3).

| Event | Effect on the log |
|---|---|
| `Instantiate` | append |
| `BufferedRPC` | append (`ownerId` = the RPC's sender) |
| `LastBufferedRPC` | replace the entry with the same `(viewId, method)` **in place**, else append |
| `Destroy` | remove every entry with that `viewId` |
| `TransferOwnership` | rewrite `ownerId` (and the frame header) of that view's entries |
| player leaves | remove every entry whose `ownerId` is that player (their views and the RPCs they sent) |
| append beyond `BUFFER_LOG_LIMIT` | not buffered; still relayed; sender gets `BufferLimit` (0.3.1) |

Consequence: a late joiner sees exactly the objects that still exist, owned by whoever owns them now, plus the buffered RPCs of players still present, in original order.

### 2.10 `StringDictionary`

```
u16 count, then count × ( string key, string value )     // strings = u16 byte length + UTF-8
```

Empty = `00 00`. Never omitted. In deltas, an empty value deletes the key.

### 2.11 View ids

`u32 viewId = (creatorPlayerId << 16) | index`.

* Instantiated views: creator = the instantiating player, index = that player's own counter starting at 0. Ownership can move; the creator bits never change.
* **Scene views**: creator = 0, index = the id assigned in the Unity editor (1..65535, unique per scene). They are never instantiated or destroyed over the network and are always owned by the **master client**; ownership follows master-client changes implicitly (no `OwnershipChangedEvent`).

### 2.12 View state payload (Unreliable / Reliable)

The Unity client serializes every `ISyncVerseObservable` on the view's GameObject, in `GetComponents` order, into one payload with no framing between components. Both sides must have the same prefab. Built-ins:

| Component | Bytes | Layout |
|---|---|---|
| `SyncTransform` | up to 40 | `position` (3×f32) if SyncPosition, `rotation` (4×f32 quaternion) if SyncRotation, `localScale` (3×f32) if SyncScale |
| `SyncAnimator` | varies | per animator parameter in order: Float f32, Int i32, Bool u8; then layer weights 1..n as f32 if SyncLayerWeights |
| `SyncRigidbody` | up to 24 | `velocity` (3×f32), `angularVelocity` (3×f32) |
| `SyncTransformAdvanced` | up to 44 | `senderTimeMs` (u32, the sender's `SyncVerseRoom.ServerTimeMs` estimate once a Pong arrived, else its local clock), then the same position / rotation / scale fields as `SyncTransform`. Receivers buffer snapshots and render one send interval (plus 3× measured arrival jitter, adaptive) behind the newest; with a shared clock they also measure `SnapshotLatencyMs` / `VisualLatencyMs`. |

Default send rate 10 Hz; `UnreliableOnChange` (default) and `Reliable` skip a tick when the bytes did not change.

---

### 2.13 Datagram side channel (WebRTC, WebTransport pilot)

Opt-in, additive, protocol stays 2. A client that never sends `DatagramBindRequest` sees no difference.

1. After `JoinAsPlayerResponse(Success)` the client sends `DatagramBindRequest(requestId)`. The server answers `DatagramBindResponse`: `Ok` with a one-time `token` (valid ~10 s, single use, bound to this socket) and the `transports` bits it works on, or `Unavailable`.
   * **Capabilities.** `transports` lists the side channels this server accepts the token on: `1` WebTransport (`url` is the session URL and already carries `?bind=<token>`), `2` WebRtc (an unordered data channel signalled with `POST <room origin>/rtc?bind=<token>`, item 6). A client tries only a transport whose flag is set; with the flag clear it must not try that transport at all (no blind `POST /rtc`). The server sets each bit only while that transport is running (`WEBTRANSPORT_PORT`, `WEBRTC_PORT`), so `transports` is 1, 2 or 3. `url` and `certHash` belong to WebTransport and are "" when it is off; `maxDatagramSize` is the smallest limit of the transports on, so a frame fits whichever one the client ends up on. The token works on exactly one of them: the first transport to claim it wins.
   * **Limits.** A connection holds at most one token: a new bind replaces the previous token. Binds are rate limited per connection (burst 3, then 1 per second) and, only if the operator sets one, capped node-wide (no cap by default: one token per connection already bounds the total); a refused bind is answered `Unavailable`, never an error or a close. Clients back off before binding again.
2. The client opens `new WebTransport(url, certHash ? { serverCertificateHashes: [{ algorithm: "sha-256", value: base64decode(certHash) }] } : {})`. Hash pinning needs a self-signed ECDSA certificate valid ≤ 14 days; production should use a CA certificate (`certHash` ""). An unknown, used or expired token is refused at the HTTP/3 `CONNECT` (403, before the session exists), and so is a second session with a token that already started one. The server also caps sessions still in their handshake (503 beyond) and closes a session that is not ready within 5 s.
   * The token rides in the URL query, so an HTTP/3 front or proxy in the path may log it. It is single use and lives ~10 s, so a logged token is worthless afterwards; do not put anything else secret in that URL.
3. Once the session is up the server sends this player's **`Unreliable` (0x33) frames as datagrams**, byte-for-byte the same frames, one frame per datagram. Frames bigger than `maxDatagramSize` (default 1100, never fragmented) keep using the WebSocket. The limit holds in both directions: the server drops a received datagram bigger than `maxDatagramSize` silently. Each frame takes exactly one path. A datagram the session cannot queue is dropped, not moved to the WebSocket. Everything else (join, props, `Reliable`, RPCs, Instantiate/Destroy, errors, the late-join replay) stays on the WebSocket, and clients drop any non-`Unreliable` frame that arrives on the side channel instead of acting on it.
4. The client may send its own `Unreliable` frames as datagrams. The server applies the same checks as on the socket (`ownerId`, view owner, `MAX_FRAMES_PER_SEC` shared with the socket); errors such as `NotOwner` arrive on the WebSocket. Any other type, a malformed datagram or a spoofed `ownerId` is **dropped silently** (never a close).
5. Lifetime: closing the WebSocket closes the session. When the session ends (network change, idle, server restart) the server falls back to the WebSocket for that player; the client may bind again, with backoff (the bind limits in item 1 apply). A new bind replaces the previous session.
6. **WebRTC** (`transports & 2`). Works in every current browser, including those without WebTransport.
   * The client creates `RTCPeerConnection({ iceServers: [] })` (or its own STUN/TURN), then `createDataChannel(<any label>, { ordered: false, maxRetransmits: 0 })`, sets the offer as local description and waits for ICE gathering to complete (cap the wait; host candidates take milliseconds). One data channel per peer connection; the server closes any further one.
   * Signalling is one request: `POST <room socket origin, ws→http, wss→https>/rtc?bind=<token>` with the offer SDP as the body, `content-type: text/plain` (a CORS "simple request", so no preflight; the server also answers `OPTIONS /rtc`). Responses: `200` + the complete answer SDP (`application/sdp`, every server candidate included, no trickle); `403` unknown, used or expired token, and a second offer with a token that already started one; `400` not an SDP offer; `413` body over 16 KB; `503` WebRTC off, the node's peer cap or opening-peer cap reached, or not started yet; `500` the WebRTC stack failed. Every response carries `access-control-allow-origin: *`. Any non-200 means: stay on the WebSocket.
   * The server answers with host candidates on one UDP port (`WEBRTC_PORT`, shared by every peer through ICE UDP mux), or with exactly one candidate `WEBRTC_PUBLIC_IP:WEBRTC_PORT` when the node is behind 1:1 NAT. It runs no STUN/TURN itself and learns the client's address from its connectivity checks, so that UDP port must be reachable from clients; a client that cannot reach it gets a failed ICE connection and stays on the WebSocket.
   * The bind takes effect when the channel opens (the token is consumed then). A peer whose channel is not open `WEBRTC_OPEN_TIMEOUT_MS` (default 5 s) after its offer arrived is closed. From then on items 3–5 apply unchanged: one frame per message, binary only (text messages are ignored), limit `maxDatagramSize`. The server drops a frame instead of queueing it once the channel has 64 KB buffered.
   * The reliability is the opener's choice; the server cannot enforce it. A channel opened reliable or ordered still works, but brings back head-of-line blocking for that client only.

Clients upgrade in the background after joining and keep the WebSocket for everything until the channel is up. When both bits are set, prefer WebRTC where WebTransport is missing and fall back to the other transport (with a new bind: the token is single use) when the first one fails. The bind round trip and the transport handshake have separate budgets: a WebTransport session is up in about one RTT after the bind, but a WebRTC channel (ICE + DTLS + SCTP) takes about 1.5 s at 70 ms RTT, so give it about 4 s. Datagrams can be reordered and duplicated: receivers keep the newest state by their own sequence/time stamp (e.g. `SyncTransformAdvanced.senderTimeMs`).

### 2.14 Seat hold and resume (feature `resume`, server 0.6.0)

A player who joined with `JoinFlags.Resume` gets a **resume credential** in the join response trailer. When that player's socket closes without `LeaveRequest` (1006, proxy timeout, network change; not 1000/1005, 4001, 4002, 4009, not a room destroy) the server **holds the seat** for `RESUME_WINDOW_MS` (default 5000, max 60000):

* Everyone else gets `PlayerConnectionEvent(ownerId = player, Suspended)`. No `PlayerLeftEvent`, no master change, no ownership change, no buffered-log pruning, tokens stay with the holder. The held player still counts toward `players` and keeps its CCU slot.
* Frames for the held player are not queued: unbuffered RPCs targeted at it and state frames sent during the gap are lost (the snapshot below catches up state and buffered entries).
* A held master stays master: master-only actions by others still get `NotMasterClient`. Use `SetMasterClient` before a planned handover, not during a hold (a held target → `InvalidTarget`).
* When the window ends the normal leave path runs (§3) with cause `resume_expired`, plus `TokenEvent(HolderGone)` for tokens it held.

**Resuming.** Open `<RoomInfo.server>?resume=1` (no ticket) and send `ResumeRequest(ownerId = your old id, credential)` as the first frame (a `PingRequest` before it is allowed). The server answers `ResumeResponse`:

* `Ok`: your id, the current master, options, full room props and public props, a **new** credential and the window. Then, exactly like a late join (§2.3): `PlayerJoinedEvent` for every other player, the buffered log, the last state frame of each view, `TokenEvent(State)` per token, and finally `PlayerConnectionEvent(ownerId = you, Resumed)` (also broadcast to everyone else). That last frame marks the end of your snapshot. Reconcile against what you had: players missing from the snapshot left; `Instantiate` for views you already have only refreshes the owner; skip buffered RPCs for views you already have.
* `NotFound` (no seat with that id, or the window ended), `Denied` (wrong, used or oversized credential) or `Unavailable`: the socket is then closed with **4010**. Join again normally.

Resuming while the old socket still looks open (half-open TCP) is allowed: the old socket is closed with **4011** and the others see only `Resumed`. A `ResumeRequest` on a normal socket gets `ResumeResponse(Denied)` (`Unavailable` when resume is off) and the socket stays.

**Credential.** 32 random bytes from the OS CSPRNG, base64url (43 chars). Issued only to the joining socket inside its binary `JoinAsPlayerResponse` (and later inside `ResumeResponse`), never broadcast, never in a URL, never logged. The server keeps only its SHA-256 and compares in constant time. It is **single use**: every successful resume rotates it, so a captured old credential is dead. It dies with the seat. One attempt per socket (a failure closes it with 4010), and each attempt costs an upgrade through the normal connection rate limit. Another player cannot steal a seat: it would need the victim's credential, which only ever went to the victim's socket; its own credential matches only its own seat.

### 2.15 Server-held tokens (feature `token`, server 0.6.0)

A token is a small server-judged "hot potato": who holds it, until when. The server is the only judge of passes and expiry, so a slow master or a dropped holder cannot decide the outcome late. Up to `MAX_TOKENS_PER_ROOM` (default 16) per room; ids are game-defined u16.

Times are the server clock of `PongResponse.serverTime` (u32 ms, wraps; compare with signed 32-bit differences). Estimate it as `serverTime + rtt/2` from your last pong.

**TokenSet** (master only, else `Rejected(NotMaster)`): creates or replaces token `tokenId`.

* `holderId`: a player id in the room (held seats count), `0xFFFF` = whoever is master client (bots run by the master; `holderKey` names the bot), or `0` = remove the token (`Removed`; `UnknownToken` if absent). Unknown player → `UnknownTarget`.
* `holderKey`: game-defined sub-holder, compared exactly by `TokenPass.fromKey`.
* `deadline`: server ms when it explodes, 0 = disarmed (held, no deadline). A deadline not in the future → `BadRequest`. New id beyond the cap → `TooManyTokens`.
* `catchGraceMs`, `maxExtendMs`: catch grace (below). Every `TokenSet` resets the extension budget.
* Accepted → `TokenEvent(Set, ownerId = master)` to everyone.

**TokenPass**: judged on arrival, in this order: `UnknownToken`; not armed → `NotArmed` (or `Expired` once it has fired); `now >= deadline` → `Expired`; the sender is not the holder (`0xFFFF`: the sender must be the master) → `NotHolder`; `fromKey != holderKey` → `WrongKey`; `toPlayerId` 0 or not in the room (`0xFFFF` allowed) → `UnknownTarget`. Accepted → `TokenEvent(Pass, ownerId = sender, fromId = previous effective holder, fromKey = previous key, holderId = toPlayerId, holderKey = toKey)` to everyone. **Catch grace**: when `deadline − now < catchGraceMs`, the deadline moves out by `min(catchGraceMs − (deadline − now), maxExtendMs − alreadyExtended)`, so a late catch gets a short window to react, capped at `maxExtendMs` in total per arm. The new `deadline` is in the event.

**Rejections** go to the sender only: `TokenEvent(Rejected, reason, ownerId = sender, fromId = sender, fromKey = the key it sent)` with the token's current holder and deadline.

**Expiry**: one timer per room. At the deadline everyone gets `TokenEvent(Expired, ownerId 0, fromId = the effective holder at that moment, fromKey = its key)`, exactly once per arm; the token stays with the holder, disarmed (`deadline` 0) until the next `TokenSet`. A held (dropped) holder still holds: nobody can pass on its behalf, and expiry names it.

**HolderGone**: when the holder leaves for good (leave, kick, or the resume window ending), or a `0xFFFF` token's room has no master left: `TokenEvent(HolderGone, ownerId 0, fromId = the leaver, fromKey)` to everyone; holder becomes 0 and the token disarmed.

**State**: late joiners and resumers get `TokenEvent(State)` per token (§2.3).

`TokenEvent.serverTime` is when the server judged the event; `deadline` is after the event (0 = disarmed).

### 2.16 Server-measured RTT (feature `rtt`, server 0.6.0)

The rooms server pings every joined socket at the WebSocket level each `RTT_PING_MS` and smooths the pong time per connection (`srtt = 0.8·srtt + 0.2·sample`). Each `RTT_BROADCAST_MS` (default 2 s) it sends `PlayerRttEvent` with every connected player's RTT (server-measured; falling back to the client-reported `lastRttMs` when no pong was measured) to the sockets that joined with `JoinFlags.Rtt`. Held players are omitted. Values are ms, clamped to 65535.

### 2.17 Room event log (server 0.6.0, operator side)

With `ROOM_EVENT_LOG_DIR` set, the server appends one JSON line per event to `<dir>/<roomId>.jsonl` (`t` = server ms on the same clock as `serverTime`, `ts` = ISO wall clock, `room`, `ev`, fields). Events: `room_created`, `room_destroyed`, `join` (name cut to 32 chars, flags), `join_refused`, `close` (code), `hold`, `resume` (`gapMs`), `resume_failed`, `leave` (cause: `leave`, `close_<code>`, `resume_expired`, `kicked`), `master` (from, to, cause), `kick`, `token_set`, `token_pass` (`leftMs`, `extendedMs`), `token_rejected` (reason), `token_expired`, `token_holder_gone`, `token_removed`, `rtt` (per player, about every 5 s), `log_truncated`. Never: IPs, tickets, credentials, payload bytes. Each file stops at `ROOM_EVENT_LOG_MAX_BYTES` (default 4 MiB) with one `log_truncated` line. Retention is the operator's job (e.g. a daily `find <dir> -name '*.jsonl' -mtime +7 -delete`). Read with `npm run room-log -- <roomId>`. Not visible to clients.

## 3. Identity, ownership, lifecycle

**Player ids**: u16, per room, from 1, never reused during the room's life. 0 = no player.

**Master client**: the first player to join. When they leave (including eviction 4008 and kicks), the next player in join order becomes master and everyone gets `MasterClientChangedEvent`. The master can hand the role to anyone with `SetMasterClient`. Master privileges: set room props / public props / options, transfer or destroy any view, own all scene views.

**Leaving** (explicit or socket close; for a player who joined with `JoinFlags.Resume`, a drop first holds the seat for the resume window, §2.14, and this runs only when the window ends), server side, in order: remove the player; delete the views they **currently own** and the log entries they **sent**; elect a new master if needed; `PlayerLeftEvent` to everyone; `MasterClientChangedEvent` if it changed; `TokenEvent(HolderGone)` for tokens it held; lobby `RoomModifiedEvent`. A view they transferred away survives. The Unity client destroys local objects owned by the leaver.

**Room lifecycle**: created by the master server → joinable and in the lobby immediately (self-host: exists on the rooms server at once; cloud: the node instantiates it on the first ticketed connect, and a room nobody connects to within 30 s is removed with `RoomDestroyedEvent`, matching the empty-room timer). Empty-room timer (`EMPTY_ROOM_TTL_MS`, default 30 s) is armed on creation and re-armed whenever the last player leaves; joining disarms it. When it fires with zero players the room is destroyed: remaining sockets are closed with `4000`, the master server drops it and the lobby gets `RoomDestroyedEvent`.

---

## 4. Hazards to keep in mind

1. `Unreliable` is "drop for slow receivers", nothing more. Ordering is still TCP ordering per connection.
2. `LastBufferedRPC` keeps the **original position** of the replaced entry; a late joiner may see it before a `BufferedRPC` that was actually sent earlier than the latest replacement.
3. Destroying a view drops RPCs other players buffered on it. Intended (matches PUN `RemoveRPCs`).
4. `RpcTarget.All` executes locally before the network sees it; use `AllViaServer` when order across clients matters.
5. Room and player props are last-writer-wins; there is no versioning.
6. Scene view ids are assigned in the editor per scene; two scenes loaded additively may collide. Keep one shared scene or partition ids.
7. `SyncVerseMessageInfo.Sender` is null for RPCs from a player that already left (possible during replay races).
8. Frames above `MAX_PAYLOAD` kill the socket with no application-level error. Keep instantiation data and RPC payloads small.
9. A late joiner's replay (buffered log + last view states) is queued in one go on open. uWebSockets.js 20.72 (server since the datagram release) queues all of it even past `MAX_BACKPRESSURE`, so a huge replay costs server memory per joiner and delays its first live frames; servers on uWS 20.48 closed the late joiner instead. Keep buffered RPC payloads small.
10. Idle eviction only sees the socket. A client whose game loop stops but whose socket stays open stops pinging and is closed after `ROOM_IDLE_EVICT_MS`: a frozen or discarded browser tab, a closed laptop lid, and also a **hidden tab** where pings stop (the JS SDK pauses pings while `document.hidden`; Unity WebGL stops its loop when the browser stops `requestAnimationFrame`). Games that must survive a tab switch should reconnect and rejoin when the page becomes visible again (4008 is the cue), or keep pinging from a timer that runs while hidden.
11. The kick ban without a token identity is by address (§2.7): it can refuse innocent players on the same network and does not stop a player who changes network.
12. With the datagram side channel (§2.13) `Unreliable` frames from one sender can arrive out of order, and the server's cached last state per view (replayed to late joiners) is the last frame **received**, which may be a reordered older one until the next frame arrives.
13. During a seat hold (§2.14) the held player misses unbuffered RPCs and state; the snapshot on resume restores state, buffered entries and tokens but not one-shot RPCs. A held master stays master for up to `RESUME_WINDOW_MS`, so master-driven logic pauses during the hold; hand over with `SetMasterClient` if that matters.
14. A resume opens a new socket: the SDK must not reuse a socket that might still be half-open. The old one gets 4011.
15. Token deadlines are on the server clock. A client that shows a countdown must convert with its pong estimate; the outcome is always the server's `TokenEvent`, never the local countdown.

---

## 5. Change checklist

- [ ] Server: enum / codec in `src/roomMessages` or `src/masterMessages`, handler in `src/servers`, tests in `test/`.
- [ ] `npm run vectors`; copy `test/vectors/rooms.json` to `syncverse-unity/Tests/Editor/rooms.json`.
- [ ] Client: enum / codec in `Runtime/{Room,Master} (syncverse-unity)`, handling in `SyncVerseRoom.cs` / `SyncVerseMaster.cs`; run EditMode tests.
- [ ] Both `CONTRACT.md` copies. Bump the protocol version if the change is not backward compatible.
