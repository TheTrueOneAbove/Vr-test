using UnityEngine;

namespace VRHorror
{
    /// <summary>
    /// Gorilla-Tag-style arm-swing locomotion on a Rigidbody.
    ///
    /// Put this on the XR rig ROOT together with a Rigidbody. Head and hands are plain Transforms
    /// (children of this object) driven by whatever tracking you use (XR Origin / OVRCameraRig),
    /// so there is no SDK dependency.
    ///
    /// How it works (runs in FixedUpdate):
    ///  * Hand motion is measured relative to the rig (so the rig moving does not fake hand motion).
    ///  * Each hand sphere-sweeps from last to current position against <see cref="surfaceMask"/>.
    ///  * While a hand is touching and pushing INTO / ALONG the surface, the body is accelerated the
    ///    opposite way (set-to-at-least, never additive, so there is no runaway speed).
    ///  * When the hand lets go the body simply keeps its velocity -> that is your launch/jump.
    ///  * Bounce reflects body speed off the touched surface; drag is applied manually
    ///    (air vs. while-touching) so it works the same on every Unity version.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public class GorillaLocomotion : MonoBehaviour
    {
        public static GorillaLocomotion Local { get; private set; }

        [Header("Tracked transforms (children of this object)")]
        [SerializeField] Transform head;
        [SerializeField] Transform leftHand;
        [SerializeField] Transform rightHand;

        [Header("Optional visual hands (NOT children of the tracked hands)")]
        [Tooltip("If set, these are placed at the tracked pose but held on the surface while touching.")]
        [SerializeField] Transform leftHandVisual;
        [SerializeField] Transform rightHandVisual;

        [Header("Collision")]
        [Tooltip("Layers hands can push off AND the body collides with. Use ONLY the Environment layer.")]
        [SerializeField] LayerMask surfaceMask = ~0;
        [SerializeField] float handRadius = 0.07f;
        [SerializeField] float bodyRadius = 0.18f;
        [SerializeField] float minBodyHeight = 0.5f;
        [SerializeField] float maxBodyHeight = 2.2f;

        [Header("Hand trigger spheres (item pickup / exit zone)")]
        [SerializeField] bool createHandTriggers = true;
        [SerializeField] float handTriggerRadius = 0.1f;

        [Header("Feel")]
        [Tooltip("How hard a hand swing translates into body speed (1 = 1:1).")]
        [SerializeField, Min(0f)] float pushStrength = 1.15f;
        [SerializeField, Min(0f)] float maxSpeed = 9f;
        [Tooltip("Hand speeds above this are treated as tracking glitches and clamped.")]
        [SerializeField, Min(0f)] float maxHandSpeed = 12f;
        [Tooltip("Hand speeds below this (m/s) are ignored so a resting hand does not jitter you around.")]
        [SerializeField, Min(0f)] float handDeadzone = 0.25f;
        [Tooltip("Sideways drag of a hand along a surface becomes forward motion. 0 = ice, 1 = full grip.")]
        [SerializeField, Range(0f, 1f)] float friction = 1f;
        [Tooltip("0 = body speed into a touched surface is absorbed, 1 = fully elastic. Also boosts push-offs.")]
        [SerializeField, Range(0f, 1.5f)] float bounce = 0.15f;
        [Tooltip("Velocity damping (1/s) while no hand touches.")]
        [SerializeField, Min(0f)] float airDrag = 0.1f;
        [Tooltip("Velocity damping (1/s) while at least one hand touches.")]
        [SerializeField, Min(0f)] float contactDrag = 2.5f;
        [SerializeField, Min(0f)] float gravityScale = 1f;

        /// <summary>Set by the role system. Monster uses > 1. Scales push and max speed.</summary>
        public float SpeedMultiplier { get; set; } = 1f;
        /// <summary>When true the body is held still (caught / eliminated).</summary>
        public bool Frozen { get; set; }
        /// <summary>Cheat menu multiplier (stacks with SpeedMultiplier).</summary>
        public float CheatSpeed { get; set; } = 1f;
        public float GravityScale { get => gravityScale; set => gravityScale = value; }
        public float Bounce { get => bounce; set => bounce = value; }

        public Transform Head => head;
        public Transform LeftHand => leftHand;
        public Transform RightHand => rightHand;

        sealed class HandState
        {
            public Transform tracked, visual;
            public Vector3 prevLocal;
            public bool initialised, touching, hasContact;
            public Vector3 normalLocal = Vector3.up;
            public Vector3 contactCenterLocal;
        }

        readonly HandState _l = new HandState();
        readonly HandState _r = new HandState();
        readonly Collider[] _overlap = new Collider[4];
        Rigidbody _rb;
        CapsuleCollider _capsule;

        Vector3 Velocity
        {
#if UNITY_6000_0_OR_NEWER
            get => _rb.linearVelocity;
            set => _rb.linearVelocity = value;
#else
            get => _rb.velocity;
            set => _rb.velocity = value;
#endif
        }

        void Awake()
        {
            Local = this;

            _rb = GetComponent<Rigidbody>();
            _rb.useGravity = true;
            _rb.constraints = RigidbodyConstraints.FreezeRotation;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            _capsule = GetComponent<CapsuleCollider>();
            if (_capsule == null) _capsule = gameObject.AddComponent<CapsuleCollider>();
            _capsule.direction = 1; // Y

            _l.tracked = leftHand; _l.visual = leftHandVisual;
            _r.tracked = rightHand; _r.visual = rightHandVisual;

            if (createHandTriggers)
            {
                CreateHandTrigger(leftHand, "HandTrigger_L");
                CreateHandTrigger(rightHand, "HandTrigger_R");
            }
        }

        void OnDestroy()
        {
            if (Local == this) Local = null;
        }

        void CreateHandTrigger(Transform hand, string objName)
        {
            if (hand == null) return;
            var go = new GameObject(objName);
            go.transform.SetParent(hand, false);
            go.layer = gameObject.layer;
            var sc = go.AddComponent<SphereCollider>();
            sc.isTrigger = true;
            sc.radius = handTriggerRadius;
        }

        /// <summary>Teleport the whole rig (round start). Resets velocity and hand history.</summary>
        public void TeleportTo(Vector3 position, float yawDegrees)
        {
            Velocity = Vector3.zero;
            var rot = Quaternion.Euler(0f, yawDegrees, 0f);
            _rb.position = position;
            _rb.rotation = rot;
            transform.SetPositionAndRotation(position, rot);
            _l.initialised = _r.initialised = false;
            Physics.SyncTransforms();
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            UpdateBodyCapsule();

            if (Frozen)
            {
                Velocity = Vector3.zero;
                _l.initialised = _r.initialised = false;
                return;
            }

            Vector3 v = Velocity;
            if (!Mathf.Approximately(gravityScale, 1f))
                v += Physics.gravity * ((gravityScale - 1f) * dt);

            float speedMul = Mathf.Max(0.01f, SpeedMultiplier * CheatSpeed);
            bool contact = ProcessHand(_l, dt, speedMul, ref v);
            contact |= ProcessHand(_r, dt, speedMul, ref v);

            v *= Mathf.Exp(-(contact ? contactDrag : airDrag) * dt);

            float cap = maxSpeed * speedMul;
            if (v.sqrMagnitude > cap * cap) v = v.normalized * cap;

            Velocity = v;
        }

        void UpdateBodyCapsule()
        {
            if (head == null) return;
            // Capsule runs from the tracking floor (rig y = 0) up to just above the head.
            // Requires the XR tracking origin mode to be FLOOR.
            Vector3 hl = transform.InverseTransformPoint(head.position);
            float h = Mathf.Max(Mathf.Clamp(hl.y + 0.08f, minBodyHeight, maxBodyHeight), bodyRadius * 2f);
            _capsule.radius = bodyRadius;
            _capsule.height = h;
            _capsule.center = new Vector3(hl.x, h * 0.5f, hl.z);
        }

        bool ProcessHand(HandState h, float dt, float speedMul, ref Vector3 v)
        {
            if (h.tracked == null) return false;

            Vector3 localNow = transform.InverseTransformPoint(h.tracked.position);
            if (!h.initialised) { h.prevLocal = localNow; h.initialised = true; }

            // Both points are expressed with the CURRENT rig transform => rig motion cancels out.
            Vector3 prevWorld = transform.TransformPoint(h.prevLocal);
            Vector3 nowWorld = transform.TransformPoint(localNow);
            h.prevLocal = localNow;

            Vector3 delta = nowWorld - prevWorld;
            float dist = delta.magnitude;
            Vector3 handVel = delta / Mathf.Max(dt, 1e-4f);
            if (handVel.sqrMagnitude > maxHandSpeed * maxHandSpeed)
                handVel = handVel.normalized * maxHandSpeed;

            bool contact = false;
            Vector3 n = transform.TransformDirection(h.normalLocal);
            PhysicsSurface surface = null;

            if (dist > 1e-4f &&
                Physics.SphereCast(prevWorld, handRadius, delta / dist, out RaycastHit hit, dist,
                                   surfaceMask, QueryTriggerInteraction.Ignore))
            {
                contact = true;
                n = hit.normal;
                Vector3 center = prevWorld + (delta / dist) * hit.distance;
                h.contactCenterLocal = transform.InverseTransformPoint(center);
                h.hasContact = true;
                hit.collider.TryGetComponent(out surface);
            }
            else
            {
                int c = Physics.OverlapSphereNonAlloc(nowWorld, handRadius, _overlap, surfaceMask,
                                                      QueryTriggerInteraction.Ignore);
                if (c > 0)
                {
                    contact = true;
                    if (!h.touching) n = dist > 1e-4f ? -(delta / dist) : Vector3.up; // keep old normal if resting
                    _overlap[0].TryGetComponent(out surface);
                }
            }

            if (!contact)
            {
                h.touching = false;
                h.hasContact = false;
                return false;
            }

            h.touching = true;
            h.normalLocal = transform.InverseTransformDirection(n);

            float effBounce = Mathf.Max(0f, bounce + (surface != null ? surface.extraBounce : 0f));
            float effFriction = Mathf.Clamp01(friction * (surface != null ? surface.frictionMultiplier : 1f));
            float effPush = pushStrength * speedMul * (surface != null ? surface.pushMultiplier : 1f);

            // 1) Body is flying into the touched surface: reflect (bounce 0 = just slide along it).
            float vn = Vector3.Dot(v, n);
            if (vn < 0f) v -= (1f + effBounce) * vn * n;

            // 2) Hand is pushing into / dragging along the surface: accelerate body the opposite way.
            float handAlongN = Vector3.Dot(handVel, n);        // < 0 means moving into the surface
            if (handVel.magnitude > handDeadzone && handAlongN < 0.15f)
            {
                float into = Mathf.Max(0f, -handAlongN);
                Vector3 tangent = handVel - handAlongN * n;
                Vector3 target = (n * (into * (1f + effBounce)) - tangent * effFriction) * effPush;

                float mag = target.magnitude;
                if (mag > 1e-3f)
                {
                    Vector3 dir = target / mag;
                    float cur = Vector3.Dot(v, dir);
                    if (cur < mag) v += dir * (mag - cur);   // raise speed along dir up to 'mag', never beyond
                }
            }
            return true;
        }

        void LateUpdate()
        {
            ApplyVisual(_l);
            ApplyVisual(_r);
        }

        void ApplyVisual(HandState h)
        {
            if (h.visual == null || h.tracked == null) return;
            Vector3 p = h.tracked.position;
            if (h.touching && h.hasContact)
            {
                Vector3 center = transform.TransformPoint(h.contactCenterLocal);
                Vector3 n = transform.TransformDirection(h.normalLocal);
                float pen = Vector3.Dot(center - p, n);
                if (pen > 0f) p += n * pen; // keep the visual hand ON the surface instead of inside it
            }
            h.visual.SetPositionAndRotation(p, h.tracked.rotation);
        }
    }
}
