using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;
using UnityEngine.XR;

namespace VRHorror
{
    /// <summary>
    /// The networked body of a player (head + 2 hands). Lives on the PhotonView prefab.
    /// The camera / locomotion rig is NOT part of this prefab: it is a single scene object, so remote
    /// players can never create a second Camera or AudioListener (which would break proximity voice).
    ///
    /// Owner: copies the local rig's head/hand poses and reads the radio button.
    /// Remote: smoothly follows the received poses. Add THIS component to the PhotonView's Observed Components.
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class NetworkAvatar : MonoBehaviourPun, IPunObservable
    {
        static readonly Dictionary<int, NetworkAvatar> ByActor = new Dictionary<int, NetworkAvatar>();
        public static NetworkAvatar Local { get; private set; }
        public static bool TryGet(int actorNumber, out NetworkAvatar avatar) => ByActor.TryGetValue(actorNumber, out avatar);

        [Header("Parts (world-space children of the avatar root)")]
        [SerializeField] Transform head;
        [SerializeField] Transform leftHand;
        [SerializeField] Transform rightHand;

        [Header("Owner-only / remote-only")]
        [Tooltip("Hidden for the owner (so you never see the inside of your own head).")]
        [SerializeField] GameObject[] hideForOwner;
        [Tooltip("Layer RemotePlayer hit colliders. Disabled for the owner so the monster can't tag itself.")]
        [SerializeField] Collider[] hitColliders;

        [Header("Visuals")]
        [SerializeField] Renderer[] tintRenderers;
        [SerializeField] Color runnerColor = new Color(0.3f, 0.8f, 1f);
        [SerializeField] Color monsterColor = new Color(1f, 0.1f, 0.1f);
        [SerializeField] Color caughtColor = new Color(0.25f, 0.25f, 0.25f);

        [Tooltip("Optional Bear-Ape body: tinted by role (fur submesh only) instead of tintRenderers.")]
        [SerializeField] BearApeSurvivorBuilder bearApe;

        [Header("Scream one-shot")]
        [SerializeField] AudioSource screamSource;
        [SerializeField] AudioClip screamClip;

        [Header("Network")]
        [SerializeField] float smoothing = 20f;

        [Header("Radio button (owner)")]
        [SerializeField] XRNode radioHand = XRNode.LeftHand;

        public Transform Head => head;
        public Transform LeftHand => leftHand;
        public Transform RightHand => rightHand;
        public int ActorNumber => photonView.OwnerActorNr;
        /// <summary>True while this player holds the radio button. Synced to everyone.</summary>
        public bool RadioActive { get; private set; }

        Vector3 _hp, _lp, _rp;
        Quaternion _hr = Quaternion.identity, _lr = Quaternion.identity, _rr = Quaternion.identity;
        bool _gotData;
        MaterialPropertyBlock _mpb;

        /// <summary>For the runtime-built avatar (BetaBootstrap). Call before the object is activated.</summary>
        public void Init(Transform h, Transform l, Transform r, Collider[] hits, AudioSource scream, AudioClip clip)
        { head = h; leftHand = l; rightHand = r; hitColliders = hits; screamSource = scream; screamClip = clip; }

        void Start()
        {
            if (bearApe == null) bearApe = GetComponentInChildren<BearApeSurvivorBuilder>();
            ByActor[ActorNumber] = this;

            if (photonView.IsMine)
            {
                Local = this;
                foreach (var go in hideForOwner) if (go != null) go.SetActive(false);
                foreach (var c in hitColliders) if (c != null) c.enabled = false;
            }

            var mgr = AsymmetricGameManager.Instance;
            if (mgr != null) { mgr.Changed += RefreshRole; RefreshRole(); }
        }

        void OnDestroy()
        {
            if (ByActor.TryGetValue(ActorNumber, out var cur) && cur == this) ByActor.Remove(ActorNumber);
            if (Local == this) Local = null;
            var mgr = AsymmetricGameManager.Instance;
            if (mgr != null) mgr.Changed -= RefreshRole;
        }

        void Update()
        {
            if (photonView.IsMine)
            {
                var rig = GorillaLocomotion.Local;
                if (rig == null) return;
                head.SetPositionAndRotation(rig.Head.position, rig.Head.rotation);
                leftHand.SetPositionAndRotation(rig.LeftHand.position, rig.LeftHand.rotation);
                rightHand.SetPositionAndRotation(rig.RightHand.position, rig.RightHand.rotation);
                RadioActive = ReadRadioButton();
            }
            else if (_gotData)
            {
                float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
                head.SetPositionAndRotation(Vector3.Lerp(head.position, _hp, k), Quaternion.Slerp(head.rotation, _hr, k));
                leftHand.SetPositionAndRotation(Vector3.Lerp(leftHand.position, _lp, k), Quaternion.Slerp(leftHand.rotation, _lr, k));
                rightHand.SetPositionAndRotation(Vector3.Lerp(rightHand.position, _rp, k), Quaternion.Slerp(rightHand.rotation, _rr, k));
            }
        }

        bool ReadRadioButton()
        {
            var dev = InputDevices.GetDeviceAtXRNode(radioHand);
            return dev.isValid && dev.TryGetFeatureValue(CommonUsages.primaryButton, out bool pressed) && pressed; // X on left
        }

        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (stream.IsWriting)
            {
                stream.SendNext(head.position);      stream.SendNext(head.rotation);
                stream.SendNext(leftHand.position);  stream.SendNext(leftHand.rotation);
                stream.SendNext(rightHand.position); stream.SendNext(rightHand.rotation);
                stream.SendNext(RadioActive);
            }
            else
            {
                _hp = (Vector3)stream.ReceiveNext();    _hr = (Quaternion)stream.ReceiveNext();
                _lp = (Vector3)stream.ReceiveNext();    _lr = (Quaternion)stream.ReceiveNext();
                _rp = (Vector3)stream.ReceiveNext();    _rr = (Quaternion)stream.ReceiveNext();
                RadioActive = (bool)stream.ReceiveNext();
                if (!_gotData)
                {
                    _gotData = true;
                    head.SetPositionAndRotation(_hp, _hr);
                    leftHand.SetPositionAndRotation(_lp, _lr);
                    rightHand.SetPositionAndRotation(_rp, _rr);
                }
            }
        }

        public void PlayScream()
        {
            if (screamSource != null && screamClip != null) screamSource.PlayOneShot(screamClip);
        }

        void RefreshRole()
        {
            var mgr = AsymmetricGameManager.Instance;
            if (mgr == null) return;
            bool caught = mgr.IsCaught(ActorNumber);
            Color c = caught ? caughtColor
                    : (mgr.State != RoundState.Waiting && mgr.GetRole(ActorNumber) == RoleType.Monster) ? monsterColor
                    : runnerColor;

            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            foreach (var r in tintRenderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor("_BaseColor", c); // URP
                _mpb.SetColor("_Color", c);     // built-in
                r.SetPropertyBlock(_mpb);
            }

            if (bearApe != null) bearApe.SetFurTint(c);

            // Caught runners cannot be tagged again.
            if (!photonView.IsMine)
                foreach (var col in hitColliders) if (col != null) col.enabled = !caught;
        }
    }
}
