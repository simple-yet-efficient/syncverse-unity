using UnityEngine;

namespace SyncVerse {
    /// <summary>
    /// Syncs every float / int / bool parameter of an Animator (in parameter order) and, optionally, layer
    /// weights. Triggers cannot be sampled, so fire them with <see cref="SetTrigger"/> which sends an RPC.
    /// </summary>
    [AddComponentMenu ("SyncVerse/Sync Animator")]
    [RequireComponent (typeof (SyncVerseView))]
    public sealed class SyncAnimator : MonoBehaviour, ISyncVerseObservable {
        public bool SyncLayerWeights = false;

        Animator animator;
        SyncVerseView view;
        AnimatorControllerParameter[] parameters;

        void Awake () {
            animator = GetComponent<Animator> ();
            view = GetComponent<SyncVerseView> ();
            if (animator == null) SyncVerseLog.Error ($"SyncAnimator on '{name}' needs an Animator on the same GameObject");
        }

        AnimatorControllerParameter[] Parameters => parameters ?? (parameters = animator != null ? animator.parameters : new AnimatorControllerParameter[0]);

        public void OnSerializeView (SyncVerseStream stream, SyncVerseMessageInfo info) {
            if (animator == null) return;
            var parms = Parameters;
            for (int i = 0; i < parms.Length; i++) {
                var p = parms[i];
                switch (p.type) {
                    case AnimatorControllerParameterType.Float:
                        if (stream.IsWriting) stream.Write (animator.GetFloat (p.nameHash));
                        else animator.SetFloat (p.nameHash, stream.ReadSingle ());
                        break;
                    case AnimatorControllerParameterType.Int:
                        if (stream.IsWriting) stream.Write (animator.GetInteger (p.nameHash));
                        else animator.SetInteger (p.nameHash, stream.ReadInt32 ());
                        break;
                    case AnimatorControllerParameterType.Bool:
                        if (stream.IsWriting) stream.Write (animator.GetBool (p.nameHash));
                        else animator.SetBool (p.nameHash, stream.ReadBool ());
                        break;
                }
            }
            if (!SyncLayerWeights) return;
            int layers = animator.layerCount;
            for (int i = 1; i < layers; i++) {
                if (stream.IsWriting) stream.Write (animator.GetLayerWeight (i));
                else animator.SetLayerWeight (i, stream.ReadSingle ());
            }
        }

        /// <summary>Fires the trigger locally and on every other client.</summary>
        public void SetTrigger (string name) {
            if (animator == null) return;
            if (view.IsMine || !view.IsAttached) animator.SetTrigger (name);
            if (view.IsAttached && view.IsMine) view.RPC (nameof (SyncVerseTrigger), RpcTarget.Others, name);
        }

        [SyncRPC]
        void SyncVerseTrigger (string name) {
            if (animator != null) animator.SetTrigger (name);
        }
    }
}
