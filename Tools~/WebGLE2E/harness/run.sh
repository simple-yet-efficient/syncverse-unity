#!/usr/bin/env bash
# Starts a SyncVerse server (WebRTC + WebTransport with a fresh self-signed cert) and a static server for the WebGL
# build, then drives two headless Chromium clients per scenario (e2e.js). Needs playwright-core next to this file.
#   SRV_DIR=<syncverse-server checkout, built, optional deps installed>  WEBGL_DIR=<build output>  bash run.sh
set -uo pipefail
H=$(cd "$(dirname "$0")" && pwd)
: "${SRV_DIR:?syncverse-server checkout}" "${WEBGL_DIR:?WebGL build folder}"
cd "$H"
openssl ecparam -name prime256v1 -genkey -noout -out key.pem 2>/dev/null
openssl req -new -x509 -key key.pem -out cert.pem -days 10 -subj "/CN=127.0.0.1" -addext "subjectAltName=IP:127.0.0.1" 2>/dev/null
P=19000
( cd "$SRV_DIR" && PORT=$P BIND_HOST=0.0.0.0 PUBLIC_URL=ws://127.0.0.1:$P WEBRTC_PORT=19100 WEBTRANSPORT_PORT=19443 \
  WEBTRANSPORT_CERT="$H/cert.pem" WEBTRANSPORT_KEY="$H/key.pem" EMPTY_ROOM_TTL_MS=2000 exec node dist/main.js ) > server.log 2>&1 &
SRV=$!
( cd "$WEBGL_DIR" && exec python3 -m http.server 18080 --bind 127.0.0.1 ) > static.log 2>&1 &
WEB=$!
trap 'kill $SRV $WEB 2>/dev/null; rm -f key.pem cert.pem' EXIT
for i in $(seq 1 40); do curl -sf http://127.0.0.1:$P/health >/dev/null && break; sleep 0.5; done
cat server.log
node e2e.js
