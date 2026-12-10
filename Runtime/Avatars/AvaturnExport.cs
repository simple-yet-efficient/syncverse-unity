using System;
using Newtonsoft.Json;

namespace SyncVerse.Avatars {
    /// <summary>
    /// What the Avaturn creator returns when the player presses "Next" (Avaturn's ExportAvatarResult). Only an
    /// <c>httpURL</c> export can be shared with the room; a <c>dataURL</c> one (the GLB inline) is too large for a prop.
    /// </summary>
    [Serializable]
    public sealed class AvaturnExport {
        public string url;
        /// <summary>"httpURL" or "dataURL".</summary>
        public string urlType;
        public string avatarId;
        public string bodyId;
        public string gender;
        public string sessionId;
        public bool avatarSupportsFaceAnimations;

        /// <summary>True when <see cref="url"/> is an https URL that can go into the <see cref="AvatarProfile.UrlProp"/> prop.</summary>
        public bool IsHttpUrl => urlType == "httpURL" && AvatarProfile.IsValidUrl (url);

        /// <summary>Parses the JSON the creator posted; null when it is not an export.</summary>
        public static AvaturnExport Parse (string json) {
            if (string.IsNullOrEmpty (json)) return null;
            try {
                var e = JsonConvert.DeserializeObject<AvaturnExport> (json);
                return e != null && !string.IsNullOrEmpty (e.url) ? e : null;
            } catch (JsonException) {
                return null;
            }
        }
    }
}
