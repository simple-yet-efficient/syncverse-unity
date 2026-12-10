using System;
using System.Threading.Tasks;
using UnityEngine;

namespace SyncVerse.Avatars {
    /// <summary>
    /// Shows the owner's avatar (the <see cref="AvatarProfile.UrlProp"/> player prop) on a networked object: put it on
    /// your Player prefab next to its <see cref="SyncVerseView"/>. The GLB is fetched through <see cref="Loader"/>,
    /// which glTFast provides when <c>com.unity.cloud.gltfast</c> is installed (assembly SyncVerse.Avatars.GltfFast);
    /// without a loader the placeholder stays and a warning is logged once. Reloads when the owner changes their prop
    /// or the view changes owner.
    /// </summary>
    [AddComponentMenu ("SyncVerse/Avatar")]
    [RequireComponent (typeof (SyncVerseView))]
    public sealed class SyncVerseAvatar : MonoBehaviour {
        [Tooltip ("Parent of the loaded model. Empty: this transform.")]
        public Transform Mount;
        [Tooltip ("Hidden while a GLB avatar is shown, shown again when it is removed or fails to load (your default character).")]
        public GameObject Placeholder;

        /// <summary>Loads a GLB from an https URL under <c>parent</c> and returns its root, or null. Set by the glTFast integration; replace it to use your own loader.</summary>
        public static Func<string, Transform, Task<GameObject>> Loader;

        /// <summary>The URL being shown (or loading), null when the owner has no avatar.</summary>
        public string Url { get; private set; }
        /// <summary>The loaded model's root, once <see cref="OnLoaded"/> fired.</summary>
        public GameObject Model { get; private set; }
        public bool IsLoading => Url != null && Model == null;

        public event Action<GameObject> OnLoaded;
        /// <summary>(url, reason)</summary>
        public event Action<string, string> OnFailed;

        static bool warnedNoLoader;
        SyncVerseView view;
        SyncVerseRoom room;
        int generation;

        void Awake () {
            view = GetComponent<SyncVerseView> ();
            if (Mount == null) Mount = transform;
        }

        void Start () {
            // After SyncVerseRoom.Spawn: the view knows its room and owner (remote prefabs are set up while inactive).
            room = view.Room ?? SyncVerseRoom.Current;
            if (room != null) {
                room.OnPlayerPropsChanged += OnPlayerProps;
                room.OnPlayerJoined += OnPlayerJoined;
            }
            view.OnOwnerChanged += OnOwnerChanged;
            Refresh ();
        }

        void OnDestroy () {
            generation++;
            if (room != null) {
                room.OnPlayerPropsChanged -= OnPlayerProps;
                room.OnPlayerJoined -= OnPlayerJoined;
            }
            if (view != null) view.OnOwnerChanged -= OnOwnerChanged;
        }

        Player Owner {
            get {
                var owner = view.Owner;
                if (owner == null && room != null && view.OwnerId != 0) room.Players.TryGetValue (view.OwnerId, out owner);
                return owner;
            }
        }

        void OnPlayerProps (Player player, StringDictionary delta) {
            if (player == Owner && delta.ContainsKey (AvatarProfile.UrlProp)) Refresh ();
        }

        void OnPlayerJoined (Player player) {
            // Late-join replay can deliver the Instantiate before the owner's PlayerJoinedEvent.
            if (player.Id == view.OwnerId) Refresh ();
        }

        void OnOwnerChanged (Player previous, Player next) {
            Refresh ();
        }

        /// <summary>Re-reads the owner's prop and loads / clears accordingly.</summary>
        public void Refresh () {
            var url = AvatarProfile.UrlOf (Owner);
            if (url == Url) return;
            Clear ();
            Url = url;
            if (url != null) Load (url, ++generation);
        }

        async void Load (string url, int gen) {
            if (Loader == null) {
                if (!warnedNoLoader) {
                    warnedNoLoader = true;
                    SyncVerseLog.Warning ("SyncVerseAvatar: no GLB loader. Install com.unity.cloud.gltfast (the SyncVerse.Avatars.GltfFast assembly registers it) or set SyncVerseAvatar.Loader.");
                }
                OnFailed?.Invoke (url, "no loader");
                return;
            }
            GameObject model = null;
            string error = null;
            try {
                model = await Loader (url, Mount);
                if (model == null) error = "load failed";
            } catch (Exception e) {
                error = e.Message;
            }
            if (this == null || gen != generation) { // destroyed or replaced meanwhile
                if (model != null) Destroy (model);
                return;
            }
            if (model == null) {
                SyncVerseLog.Warning ($"SyncVerseAvatar: could not load {url}: {error}");
                OnFailed?.Invoke (url, error);
                return;
            }
            Model = model;
            if (Placeholder != null) Placeholder.SetActive (false);
            OnLoaded?.Invoke (model);
        }

        void Clear () {
            generation++;
            Url = null;
            if (Model != null) Destroy (Model);
            Model = null;
            if (Placeholder != null) Placeholder.SetActive (true);
        }
    }
}
