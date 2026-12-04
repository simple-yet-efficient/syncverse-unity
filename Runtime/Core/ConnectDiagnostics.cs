using System;
using Newtonsoft.Json;
using UnityEngine.Networking;

namespace SyncVerse {
    /// <summary>Answer of a server's <c>/check</c> endpoint: why a connection was (or would be) refused.</summary>
    public sealed class ConnectCheckResult {
        [JsonProperty ("ok")] public bool Ok;
        [JsonProperty ("code")] public ConnectErrorCode Code;
        [JsonProperty ("message")] public string Message;
        /// <summary>HTTP status of the check (0 = no response).</summary>
        [JsonIgnore] public long HttpStatus;

        /// <summary>The server gave a concrete refusal reason.</summary>
        [JsonIgnore] public bool IsRefusal => !Ok && Code != ConnectErrorCode.Unknown;

        public override string ToString () {
            return Ok ? "ok" : $"{Code} ({HttpStatus}): {Message}";
        }
    }

    /// <summary>
    /// Servers refuse bad connections before the WebSocket upgrade (HTTP 401/403/404/426/429/503), but neither browsers
    /// nor SimpleWebTransport expose that status. After a failed handshake the SDK asks <c>GET .../check</c> on the same
    /// URL, which answers the same decision as JSON. Successful connects never call this.
    /// </summary>
    public static class ConnectDiagnostics {
        public const int TimeoutSeconds = 5;

        /// <summary>
        /// ws://host:port/path?q → http://host:port/path/check?q (wss → https). Null if the URL cannot be parsed.
        /// </summary>
        public static string CheckUrl (string wsUrl) {
            if (string.IsNullOrEmpty (wsUrl)) return null;
            if (!Uri.TryCreate (wsUrl, UriKind.Absolute, out var uri)) return null;
            string scheme;
            switch (uri.Scheme) {
                case "ws": case "http": scheme = "http"; break;
                case "wss": case "https": scheme = "https"; break;
                default: return null;
            }
            var builder = new UriBuilder (uri) { Scheme = scheme, Port = uri.IsDefaultPort ? -1 : uri.Port };
            builder.Path = uri.AbsolutePath.TrimEnd ('/') + "/check";
            // UriBuilder.Query adds its own '?'.
            builder.Query = uri.Query.Length > 1 ? uri.Query.Substring (1) : string.Empty;
            return builder.Uri.AbsoluteUri;
        }

        /// <summary>Parses a check body. Unparsable or empty bodies become an Unknown, not-ok result.</summary>
        public static ConnectCheckResult Parse (string body, long httpStatus) {
            ConnectCheckResult result = null;
            if (!string.IsNullOrEmpty (body)) {
                try {
                    result = JsonConvert.DeserializeObject<ConnectCheckResult> (body);
                } catch (Exception) {
                    result = null;
                }
            }
            if (result == null) {
                result = new ConnectCheckResult {
                    Ok = false,
                    Code = ConnectErrorCode.Unknown,
                    Message = httpStatus == 0 ? "server unreachable" : $"unexpected response (HTTP {httpStatus})",
                };
            }
            result.HttpStatus = httpStatus;
            if (result.Message == null) result.Message = string.Empty;
            return result;
        }

        /// <summary>Asks the server why <paramref name="wsUrl"/> is refused. <paramref name="done"/> runs on the main thread.</summary>
        public static void Check (string wsUrl, Action<ConnectCheckResult> done) {
            string url = CheckUrl (wsUrl);
            if (url == null) {
                done?.Invoke (new ConnectCheckResult { Ok = false, Code = ConnectErrorCode.Unknown, Message = "invalid URL" });
                return;
            }
            UnityWebRequest request;
            try {
                request = UnityWebRequest.Get (url);
            } catch (Exception ex) {
                done?.Invoke (new ConnectCheckResult { Ok = false, Code = ConnectErrorCode.Unknown, Message = ex.Message });
                return;
            }
            request.timeout = TimeoutSeconds;
            var op = request.SendWebRequest ();
            op.completed += (_) => {
                ConnectCheckResult result;
                try {
                    string body = request.downloadHandler != null ? request.downloadHandler.text : null;
                    result = Parse (body, request.responseCode);
                    if (result.HttpStatus == 0 && !string.IsNullOrEmpty (request.error)) result.Message = request.error;
                } finally {
                    request.Dispose ();
                }
                done?.Invoke (result);
            };
        }
    }
}
