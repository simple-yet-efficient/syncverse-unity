# WebGL datagram end-to-end check

Proves the datagram side channel in a real Unity WebGL player: two headless Chromium clients join one room and send
`Unreliable` state. Four scenarios: default (expect WebRtc), `RTCPeerConnection` removed (expect WebTransport), both
removed (expect WebSocket), `?dg=0` (expect WebSocket, disabled). Each prints the clients' readout lines
(`SyncVerseTransportReadout.Describe`, received datagrams, remote view moves) and the server `/metrics` deltas
(`syncverse_webrtc_peers`, `syncverse_webrtc_answered`, `syncverse_datagram_*`).

1. Build the player (Unity 6 image; on fleet boxes go through `aq-unity-docker`), from a scratch folder holding a copy
   of `project/` as `proj/`, an empty `out/`, and the package at `pkg/`:

   ```bash
   docker run --rm -v "$PWD/pkg:/pkg" -v "$PWD/proj:/proj" -v "$PWD/out:/out" unityci/editor:ubuntu-6000.3.30f1-webgl-4 \
     unity-editor -batchmode -nographics -projectPath /proj -buildTarget WebGL -executeMethod E2EBuild.Build -logFile /out/build.log
   ```

2. Build syncverse-server (`npm ci && npm run build`; the optional `node-datachannel` and `@fails-components/webtransport`
   packages must install).
3. In `harness/`: `npm i playwright-core@<version matching your Chromium>`, then
   `SRV_DIR=... WEBGL_DIR=.../out/webgl bash run.sh`. Results land in `results.json`.

Delete `proj/Library` and `out/` afterwards (about 0.9 GB).
