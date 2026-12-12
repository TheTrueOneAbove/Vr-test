using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace VRHorror
{
    /// <summary>
    /// Local rig, enabled only while this player is the Monster (LocalRoleController toggles it).
    /// Polls a sphere at each hand + the head for remote avatars' hit colliders (layer RemotePlayer)
    /// and asks the master to tag them. Only the monster's own client does this, the master validates.
    /// </summary>
    public class MonsterAttack : MonoBehaviour
    {
        [SerializeField] Transform head;
        [SerializeField] Transform leftHand;
        [SerializeField] Transform rightHand;
        [Tooltip("Layer(s) of the remote avatar hit colliders (RemotePlayer).")]
        [SerializeField] LayerMask remotePlayerMask;
        [SerializeField] float handTagRadius = 0.22f;
        [SerializeField] float bodyTagRadius = 0.35f;
        [SerializeField] float perVictimCooldown = 1f;

        readonly Collider[] _buf = new Collider[8];
        readonly Dictionary<int, float> _lastTag = new Dictionary<int, float>();

        void FixedUpdate()
        {
            var mgr = AsymmetricGameManager.Instance;
            if (mgr == null || !mgr.LocalIsMonster) return;
            Check(mgr, leftHand, handTagRadius, XRNode.LeftHand);
            Check(mgr, rightHand, handTagRadius, XRNode.RightHand);
            Check(mgr, head, bodyTagRadius, XRNode.Head);
        }

        void Check(AsymmetricGameManager mgr, Transform t, float radius, XRNode hapticNode)
        {
            if (t == null) return;
            int n = Physics.OverlapSphereNonAlloc(t.position, radius, _buf, remotePlayerMask,
                                                  QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                var avatar = _buf[i].GetComponentInParent<NetworkAvatar>();
                if (avatar == null || avatar.photonView.IsMine) continue;
                int actor = avatar.ActorNumber;
                if (!mgr.IsActiveRunner(actor)) continue;
                if (_lastTag.TryGetValue(actor, out float last) && Time.time - last < perVictimCooldown) continue;

                _lastTag[actor] = Time.time;
                mgr.RequestTag(actor);
                Haptic(hapticNode);
            }
        }

        static void Haptic(XRNode node)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            if (d.isValid && d.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                d.SendHapticImpulse(0, 0.9f, 0.2f);
        }
    }
}
