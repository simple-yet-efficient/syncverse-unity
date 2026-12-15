// SyncVerse datagram side channel for WebGL players (CONTRACT §2.13, pilot).
// A port of syncverse-js packages/client/src/datagram.ts (webTransportDatagrams / webRtcDatagrams): same setup,
// same budgets, same congestion rule (drop, never queue). C# side: Runtime/Transport/WebGLDatagramConnector.cs.
// Kinds: 1 = WebTransport, 2 = WebRTC (DatagramTransport bits).
const SyncVerseDg = {
    channels: [],
    next: 1,

    caps: function () {
        var c = 0;
        if (typeof WebTransport === "function") c |= 1;
        if (typeof RTCPeerConnection === "function") c |= 2;
        return c;
    },

    b64: function (s) {
        return Uint8Array.from(atob(s), function (c) { return c.charCodeAt(0); });
    },

    // ws(s)://host:port/... -> http(s)://host:port/rtc
    rtcSignalUrl: function (roomUrl) {
        var u = new URL(roomUrl.replace(/^ws/, "http"));
        return u.protocol + "//" + u.host + "/rtc";
    },

    // Rejects when `signal` aborts, running `onAbort` first (close whatever is half open).
    race: function (p, signal, onAbort) {
        return new Promise(function (resolve, reject) {
            var abort = function () {
                onAbort();
                reject(new Error("aborted"));
            };
            if (signal.aborted) return abort();
            signal.addEventListener("abort", abort, { once: true });
            p.then(resolve, reject).finally(function () { signal.removeEventListener("abort", abort); });
        });
    },

    // Promise chains rather than async/await: Unity 2021.3's Emscripten optimizer predates async parsing.
    webTransport: function (bind, signal) {
        return Promise.resolve().then(function () {
            if (!(bind.transports & 1) || !bind.url) throw new Error("server has no WebTransport");
            if (typeof WebTransport !== "function") throw new Error("WebTransport unavailable");
            var wt = new WebTransport(bind.url, bind.certHash ? { serverCertificateHashes: [{ algorithm: "sha-256", value: SyncVerseDg.b64(bind.certHash) }] } : {});
            var kill = function () { try { wt.close(); } catch (e) { /* not open */ } };
            wt.closed.catch(function () {});
            return SyncVerseDg.race(wt.ready, signal, kill).then(function () {
                // Safari 26.4+ has WebTransport, but some iOS builds resolve `ready` without `datagrams` (WebKit bug 322201).
                if (!wt.datagrams || !wt.datagrams.writable || !wt.datagrams.readable) {
                    kill();
                    throw new Error("WebTransport datagrams unavailable");
                }
                var writer = wt.datagrams.writable.getWriter();
                var open = true;
                var ch = {
                    kind: 1, onframe: null, onclose: null, dropped: 0,
                    send: function (frame) {
                        if (!open) return false;
                        // A full queue drops the frame (stale state is worthless); it is not moved to the WebSocket.
                        if (writer.desiredSize === null || writer.desiredSize > 0) writer.write(frame).catch(function () {});
                        else ch.dropped++;
                        return true;
                    },
                    close: function () { open = false; kill(); },
                };
                var ended = function () {
                    if (!open) return;
                    open = false;
                    if (ch.onclose) ch.onclose();
                };
                wt.closed.then(ended, ended);
                var reader = wt.datagrams.readable.getReader();
                var pump = function () {
                    return reader.read().then(function (r) {
                        if (r.done) return;
                        if (r.value && ch.onframe) ch.onframe(r.value);
                        return pump();
                    });
                };
                pump().catch(function () { /* session reset */ }).then(ended);
                return ch;
            });
        });
    },

    webRtc: function (bind, signal) {
        return Promise.resolve().then(function () {
            if (!(bind.transports & 2)) throw new Error("server has no WebRTC");
            if (typeof RTCPeerConnection !== "function") throw new Error("WebRTC unavailable");
            var pc = new RTCPeerConnection({ iceServers: [] });
            var dc = pc.createDataChannel("sv", { ordered: false, maxRetransmits: 0 });
            dc.binaryType = "arraybuffer";
            var kill = function () { try { dc.close(); pc.close(); } catch (e) { /* closed */ } };
            var setup = pc.createOffer().then(function (offer) {
                return pc.setLocalDescription(offer);
            }).then(function () {
                // Host candidates only: gathering is quick, but cap it anyway.
                return new Promise(function (resolve) {
                    if (pc.iceGatheringState === "complete") return resolve();
                    var t;
                    var onChange = function () { if (pc.iceGatheringState === "complete") done(); };
                    var done = function () {
                        clearTimeout(t);
                        pc.removeEventListener("icegatheringstatechange", onChange);
                        resolve();
                    };
                    t = setTimeout(done, 400);
                    pc.addEventListener("icegatheringstatechange", onChange);
                });
            }).then(function () {
                var base = SyncVerseDg.rtcSignalUrl(bind.roomUrl);
                return fetch(base + (base.indexOf("?") >= 0 ? "&" : "?") + "bind=" + encodeURIComponent(bind.token), {
                    method: "POST",
                    headers: { "content-type": "text/plain" },
                    body: pc.localDescription.sdp,
                    signal: signal,
                });
            }).then(function (res) {
                if (!res.ok) throw new Error("rtc signalling " + res.status);
                return res.text();
            }).then(function (sdp) {
                return pc.setRemoteDescription({ type: "answer", sdp: sdp });
            }).then(function () {
                if (dc.readyState === "open") return;
                return new Promise(function (resolve, reject) {
                    dc.onopen = function () { resolve(); };
                    dc.onclose = function () { reject(new Error("data channel closed")); };
                    // ICE or DTLS failed: say so now instead of waiting out the budget.
                    pc.onconnectionstatechange = function () {
                        if (pc.connectionState === "failed") reject(new Error("rtc connection failed"));
                    };
                });
            });
            return SyncVerseDg.race(setup, signal, kill).then(function () {
                var open = true;
                var ch = {
                    kind: 2, onframe: null, onclose: null, dropped: 0,
                    send: function (frame) {
                        if (!open || dc.readyState !== "open") return false;
                        // ~64 KB queued means the path is congested: drop state instead of queueing it.
                        if (dc.bufferedAmount < 65536) dc.send(frame);
                        else ch.dropped++;
                        return true;
                    },
                    close: function () { open = false; kill(); },
                };
                var ended = function () {
                    if (!open) return;
                    open = false;
                    kill();
                    if (ch.onclose) ch.onclose();
                };
                dc.onmessage = function (ev) { if (ch.onframe) ch.onframe(new Uint8Array(ev.data)); };
                dc.onclose = ended;
                pc.onconnectionstatechange = function () {
                    if (pc.connectionState === "failed" || pc.connectionState === "closed") ended();
                };
                return ch;
            }, function (err) {
                kill();
                throw err;
            });
        });
    },

    // Strings to C#: malloc'd UTF-8, freed right after the callback returns.
    withString: function (s, fn) {
        var n = lengthBytesUTF8(s) + 1;
        var p = _malloc(n);
        stringToUTF8(s, p, n);
        try { fn(p); } finally { _free(p); }
    },
};

function SyncVerseDg_Caps() {
    return SyncVerseDg.caps();
}

// Returns a handle > 0. Then exactly one of openCb(handle) / failCb(handle, reason); after an open, msgCb(handle, ptr,
// len) per frame and at most one closeCb(handle). SyncVerseDg_Close silences all of them.
function SyncVerseDg_Open(kind, urlPtr, tokenPtr, certHashPtr, roomUrlPtr, transports, timeoutMs, openCb, failCb, msgCb, closeCb) {
    var bind = {
        url: UTF8ToString(urlPtr),
        token: UTF8ToString(tokenPtr),
        certHash: UTF8ToString(certHashPtr),
        roomUrl: UTF8ToString(roomUrlPtr),
        transports: transports,
    };
    var handle = SyncVerseDg.next++;
    var slot = { ch: null, live: true, ac: new AbortController() };
    SyncVerseDg.channels[handle] = slot;
    var timer = setTimeout(function () { slot.ac.abort(); }, timeoutMs);
    var fail = function (why) {
        if (!slot.live) return;
        slot.live = false;
        SyncVerseDg.channels[handle] = undefined;
        SyncVerseDg.withString(why, function (p) { {{{ makeDynCall('vii', 'failCb') }}}(handle, p); });
    };
    var connect = kind === 2 ? SyncVerseDg.webRtc : SyncVerseDg.webTransport;
    connect(bind, slot.ac.signal).then(function (ch) {
        clearTimeout(timer);
        if (!slot.live) {
            ch.close();
            return;
        }
        if (slot.ac.signal.aborted) {
            ch.close();
            return fail("timeout");
        }
        slot.ch = ch;
        ch.onframe = function (f) {
            if (!slot.live) return;
            var p = _malloc(f.length);
            HEAPU8.set(f, p);
            try { {{{ makeDynCall('viii', 'msgCb') }}}(handle, p, f.length); } finally { _free(p); }
        };
        ch.onclose = function () {
            if (!slot.live) return;
            slot.live = false;
            // The slot stays until SyncVerseDg_Close so C# can still read the drop count.
            {{{ makeDynCall('vi', 'closeCb') }}}(handle);
        };
        {{{ makeDynCall('vi', 'openCb') }}}(handle);
    }, function (err) {
        clearTimeout(timer);
        fail(slot.ac.signal.aborted ? "timeout" : String((err && err.message) || err));
    });
    return handle;
}

function SyncVerseDg_Send(handle, arrayPtr, offset, length) {
    var slot = SyncVerseDg.channels[handle];
    if (!slot || !slot.ch) return false;
    var start = arrayPtr + offset;
    // A copy: the channel may hold the bytes after this returns.
    return slot.ch.send(new Uint8Array(HEAPU8.buffer.slice(start, start + length)));
}

function SyncVerseDg_Dropped(handle) {
    var slot = SyncVerseDg.channels[handle];
    return slot && slot.ch ? slot.ch.dropped : 0;
}

function SyncVerseDg_Close(handle) {
    var slot = SyncVerseDg.channels[handle];
    SyncVerseDg.channels[handle] = undefined;
    if (!slot) return;
    slot.live = false;
    slot.ac.abort();
    if (slot.ch) slot.ch.close();
}

const SyncVerseDgLib = {
    $SyncVerseDg: SyncVerseDg,
    SyncVerseDg_Caps,
    SyncVerseDg_Open,
    SyncVerseDg_Send,
    SyncVerseDg_Dropped,
    SyncVerseDg_Close,
};
autoAddDeps(SyncVerseDgLib, '$SyncVerseDg');
mergeInto(LibraryManager.library, SyncVerseDgLib);
