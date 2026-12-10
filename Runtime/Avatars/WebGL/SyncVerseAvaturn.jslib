// The Avaturn creator in a WebGL build: an iframe over the canvas speaking Avaturn's SDK handshake (the protocol of
// @avaturn/sdk 1.1, "v1.avaturn-sdk"), so no JavaScript package or template change is needed. Results reach the
// SyncVerse.AvaturnCreator GameObject through SendMessage: OnAvaturnExport(json) | OnAvaturnClosed("") | OnAvaturnError(text).
mergeInto(LibraryManager.library, {
    SyncVerseAvaturnOpen: function (urlPtr, goPtr) {
        var url = UTF8ToString(urlPtr);
        var go = UTF8ToString(goPtr);
        var S = window.__syncverseAvaturn || (window.__syncverseAvaturn = {});
        if (S.close) S.close(true);
        var send = function (method, payload) {
            var fn = typeof SendMessage === "function" ? SendMessage : (typeof Module !== "undefined" && Module.SendMessage);
            if (fn) fn(go, method, payload || "");
        };
        var SRC = "v1.avaturn-sdk", EXPECT = "v1.avaturn-sdk-server";
        var handshake = { url: document.location.href, environment: JSON.stringify({ engine: "Unity", version: "syncverse", platform: "WebGL" }), version: "1.1.4" };
        var done = false;

        var overlay = document.createElement("div");
        overlay.setAttribute("style", "position:fixed;inset:0;z-index:2147483000;display:flex;flex-direction:column;background:#08090b;color:#e7e9ee;font:500 13px system-ui,sans-serif;");
        var bar = document.createElement("div");
        bar.setAttribute("style", "display:flex;align-items:center;justify-content:space-between;gap:10px;padding:8px 12px;border-bottom:1px solid #2a2d33;background:#0e1013;");
        var title = document.createElement("span");
        title.textContent = "Your avatar — build it, then press Next.";
        var close = document.createElement("button");
        close.type = "button";
        close.textContent = "✕";
        close.setAttribute("aria-label", "Close the avatar creator");
        close.setAttribute("style", "width:34px;height:34px;border:1px solid #3a3d45;border-radius:6px;background:#15181d;color:inherit;font-size:16px;cursor:pointer;");
        bar.appendChild(title);
        bar.appendChild(close);
        var iframe = document.createElement("iframe");
        iframe.src = url + (url.indexOf("?") < 0 ? "?" : "&") + "sdk=true";
        iframe.setAttribute("allow", "camera *; clipboard-write");
        iframe.setAttribute("allowfullscreen", "");
        iframe.setAttribute("style", "flex:1 1 auto;min-height:0;width:100%;border:0;background:#08090b;");
        overlay.appendChild(bar);
        overlay.appendChild(iframe);
        document.body.appendChild(overlay);

        var post = function (type, eventName, key, data) {
            if (!iframe.contentWindow) return;
            iframe.contentWindow.postMessage({ type: type, source: SRC, eventName: eventName, key: key, date: Date.now(), data: data, isOk: true }, "*");
        };
        var shaken = false;
        var tries = 0;
        var timer = setInterval(function () {
            if (shaken || ++tries > 60) { clearInterval(timer); return; }
            post("MESSAGE", "sdk_handshake", "sdk_handshake", handshake);
        }, 500);
        var onMessage = function (e) {
            var m = e.data;
            if (!m || typeof m !== "object" || m.source !== EXPECT) return;
            if (m.type === "RESPONSE") {
                if (m.key === "sdk_handshake") {
                    shaken = true;
                    post("MESSAGE", "sdk_handshake_confirmation", "sdk_handshake_confirmation", handshake);
                }
                return;
            }
            if (m.type !== "MESSAGE") return;
            if (m.eventName === "ask_for_defaults") {
                post("RESPONSE", "ask_for_defaults", m.key, undefined);
            } else if (m.eventName === "callback_event" && m.key === "export") {
                done = true;
                send("OnAvaturnExport", JSON.stringify(m.data || {}));
                S.close(true);
            } else if (m.eventName === "report_error") {
                send("OnAvaturnError", String((m.data && (m.data.message || m.data.error)) || m.data || "error"));
            }
        };
        window.addEventListener("message", onMessage);
        S.close = function (silent) {
            clearInterval(timer);
            window.removeEventListener("message", onMessage);
            if (overlay.parentNode) overlay.parentNode.removeChild(overlay);
            S.close = null;
            if (!silent && !done) send("OnAvaturnClosed", "");
        };
        close.onclick = function () { S.close(false); };
    },

    SyncVerseAvaturnClose: function () {
        var S = window.__syncverseAvaturn;
        if (S && S.close) S.close(false);
    }
});
