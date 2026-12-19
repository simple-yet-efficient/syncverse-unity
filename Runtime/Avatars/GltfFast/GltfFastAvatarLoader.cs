// Compiled only when com.unity.cloud.gltfast (or com.atteneder.gltfast) is in the project: the asmdef next to this
// file sets SYNCVERSE_GLTFAST through a version define and is constrained to it, so projects without glTFast never see
// a missing reference. The guard below keeps headless compile checks happy too.
#if SYNCVERSE_GLTFAST
using System;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;

namespace SyncVerse.Avatars {
    /// <summary>Registers glTFast as <see cref="SyncVerseAvatar.Loader"/> before the first scene loads.</summary>
    public static class GltfFastAvatarLoader {
        [RuntimeInitializeOnLoadMethod (RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register () {
            if (SyncVerseAvatar.Loader == null) SyncVerseAvatar.Loader = LoadAsync;
        }

        /// <summary>Downloads and instantiates a GLB under <paramref name="parent"/>; null when it cannot be loaded.</summary>
        public static async Task<GameObject> LoadAsync (string url, Transform parent) {
            if (!AvatarProfile.IsValidUrl (url)) return null;
            var gltf = new GltfImport ();
            if (!await gltf.Load (new Uri (url))) return null;
            var root = new GameObject ("Avatar");
            root.transform.SetParent (parent, false);
            if (await gltf.InstantiateMainSceneAsync (root.transform)) return root;
            UnityEngine.Object.Destroy (root);
            return null;
        }
    }
}
#endif
