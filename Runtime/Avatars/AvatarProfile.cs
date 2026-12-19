using System;
using System.Collections.Generic;
using UnityEngine;

namespace SyncVerse.Avatars {
    /// <summary>
    /// The player's avatar as a player property, shared with every SyncVerse client (the web island draws the same
    /// prop). <see cref="UrlProp"/> holds the https URL of a GLB (an Avaturn export, or any glTF you host);
    /// <see cref="PortraitProp"/> is a small image some clients add, ignored here. The URL is remembered in PlayerPrefs
    /// so a returning player keeps their avatar without opening the creator again.
    /// </summary>
    public static class AvatarProfile {
        /// <summary>Player prop: https URL of the avatar GLB.</summary>
        public const string UrlProp = "avatar";
        /// <summary>Player prop: base64 image of the head, written by 2D clients (the web island). Not produced here.</summary>
        public const string PortraitProp = "avatarPic";
        public const int UrlMax = 512;
        const string PrefsKey = "SyncVerse.AvatarUrl";

        /// <summary>https, absolute, no whitespace, at most <see cref="UrlMax"/> characters. Anything else is "no avatar".</summary>
        public static bool IsValidUrl (string url) {
            if (string.IsNullOrEmpty (url) || url.Length > UrlMax) return false;
            foreach (char c in url) if (char.IsWhiteSpace (c) || char.IsControl (c)) return false;
            return Uri.TryCreate (url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
        }

        /// <summary>The URL when valid, otherwise null.</summary>
        public static string Sanitize (string url) {
            return IsValidUrl (url) ? url : null;
        }

        /// <summary>The avatar URL in a player's props (null when absent or invalid).</summary>
        public static string UrlOf (IReadOnlyDictionary<string, string> props) {
            return props != null && props.TryGetValue (UrlProp, out var url) ? Sanitize (url) : null;
        }

        public static string UrlOf (Player player) {
            return player == null ? null : UrlOf (player.Props);
        }

        /// <summary>Props for <see cref="SyncVerseRoom.Join"/>: <paramref name="extra"/> plus the avatar when valid.</summary>
        public static StringDictionary JoinProps (string url, StringDictionary extra = null) {
            var props = new StringDictionary (extra);
            url = Sanitize (url);
            if (url != null) props[UrlProp] = url;
            else props.Remove (UrlProp);
            return props;
        }

        /// <summary>Delta for <see cref="Player.SetCustomProperties"/>: sets the URL, or deletes the prop (empty string) when null or invalid.</summary>
        public static StringDictionary Delta (string url) {
            return new StringDictionary { [UrlProp] = Sanitize (url) ?? string.Empty };
        }

        /// <summary>The remembered avatar URL (PlayerPrefs), or null.</summary>
        public static string Load () {
            return Sanitize (PlayerPrefs.GetString (PrefsKey, string.Empty));
        }

        /// <summary>Remembers the URL for the next session; null forgets it.</summary>
        public static void Save (string url) {
            url = Sanitize (url);
            if (url == null) PlayerPrefs.DeleteKey (PrefsKey);
            else PlayerPrefs.SetString (PrefsKey, url);
            PlayerPrefs.Save ();
        }

        /// <summary>
        /// Sets (or with null removes) the local player's avatar: remembered, and sent to the room when joined. Every
        /// <see cref="SyncVerseAvatar"/> of this player's views reloads.
        /// </summary>
        public static void Apply (SyncVerseRoom room, string url) {
            Save (url);
            if (room != null && room.IsJoined) room.LocalPlayer.SetCustomProperties (Delta (url));
        }
    }
}
