// Two headless Chromium clients per scenario in one room; prints the clients' E2E lines and server /metrics deltas.
const { chromium } = require("playwright-core");
const SERVER = "ws://127.0.0.1:19000", METRICS = "http://127.0.0.1:19000/metrics";
const PAGE = "http://127.0.0.1:18080/index.html";
const SECS = Number(process.env.E2E_SECS || 20);

async function metrics() {
    const t = await (await fetch(METRICS)).text();
    const m = {};
    for (const l of t.split("\n")) { const p = l.match(/^(syncverse_\w+) (\S+)$/); if (p) m[p[1]] = Number(p[2]); }
    return m;
}
const KEYS = ["syncverse_webrtc_peers", "syncverse_webrtc_answered", "syncverse_datagram_sessions", "syncverse_datagram_frames_in",
    "syncverse_datagram_frames_out", "syncverse_datagram_dropped", "syncverse_datagram_rejected", "syncverse_datagram_binds_refused", "syncverse_players"];

const SCENARIOS = [
    { name: "default (expect WebRtc)", query: "", init: "" },
    { name: "no RTCPeerConnection (expect WebTransport)", query: "", init: "delete window.RTCPeerConnection; delete window.webkitRTCPeerConnection;" },
    { name: "no RTC, no WebTransport (expect WebSocket)", query: "", init: "delete window.RTCPeerConnection; delete window.webkitRTCPeerConnection; delete window.WebTransport;" },
    { name: "UseDatagrams off (expect WebSocket, disabled)", query: "&dg=0", init: "" },
];

(async () => {
    const browser = await chromium.launch({ headless: true, args: ["--use-gl=angle", "--use-angle=swiftshader", "--enable-unsafe-swiftshader", "--ignore-gpu-blocklist"] });
    const only = process.env.E2E_ONLY ? Number(process.env.E2E_ONLY) : -1;
    const results = [];
    for (let i = 0; i < SCENARIOS.length; i++) {
        if (only >= 0 && only !== i) continue;
        const sc = SCENARIOS[i];
        const room = `e2e-${i}-${Date.now()}`;
        console.log(`\n==== scenario ${i}: ${sc.name} (room ${room})`);
        const before = await metrics();
        let peak = {};
        const clients = [];
        for (const who of ["A", "B"]) {
            const ctx = await browser.newContext();
            if (sc.init) await ctx.addInitScript(sc.init);
            const page = await ctx.newPage();
            const log = [];
            page.on("console", (msg) => {
                const t = msg.text();
                if (/E2E|SyncVerse|datagram|WebTransport|rtc|error/i.test(t)) { log.push(t); if (!/E2E stat/.test(t)) console.log(`[${who}] ${t}`); }
            });
            page.on("pageerror", (e) => console.log(`[${who}] pageerror ${e.message}`));
            await page.goto(`${PAGE}?server=${encodeURIComponent(SERVER)}&room=${room}${sc.query}`);
            clients.push({ who, ctx, page, log });
            if (who === "A") await page.waitForTimeout(3000);
        }
        for (let s = 0; s < SECS; s++) {
            await clients[0].page.waitForTimeout(1000);
            const m = await metrics();
            for (const k of ["syncverse_webrtc_peers", "syncverse_datagram_sessions", "syncverse_players"]) peak[k] = Math.max(peak[k] || 0, m[k] || 0);
        }
        const after = await metrics();
        const res = { scenario: sc.name, clients: {}, metrics: {} };
        for (const c of clients) {
            const stats = c.log.filter((l) => l.startsWith("E2E stat"));
            res.clients[c.who] = { last: stats[stats.length - 1] || "(no stat line)", transport: c.log.filter((l) => l.startsWith("E2E transport")) };
            console.log(`[${c.who}] ${res.clients[c.who].last}`);
        }
        for (const k of KEYS) res.metrics[k] = { before: before[k], after: after[k], peak: peak[k] };
        console.log("metrics:", JSON.stringify(res.metrics));
        results.push(res);
        for (const c of clients) await c.ctx.close();
        await new Promise((r) => setTimeout(r, 4000));
    }
    await browser.close();
    require("fs").writeFileSync("results.json", JSON.stringify(results, null, 2));
    console.log("\nRESULTS written");
})().catch((e) => { console.error(e); process.exit(1); });
