using UnityEngine;

namespace VRHorror
{
    /// <summary>
    /// Optional per-surface tuning for hand pushes. Put it on any collider that is on the
    /// Environment layer (trampoline walls, ice floor, sticky mud, ...).
    /// </summary>
    [DisallowMultipleComponent]
    public class PhysicsSurface : MonoBehaviour
    {
        [Tooltip("Added to the global bounce of GorillaLocomotion (0 = no change, 0.5 = trampoline-ish).")]
        public float extraBounce = 0f;

        [Tooltip("Multiplies the sideways (dragging) push. 0 = ice, 1 = normal, >1 = very grippy.")]
        [Min(0f)] public float frictionMultiplier = 1f;

        [Tooltip("Multiplies how hard hands push the player off this surface.")]
        [Min(0f)] public float pushMultiplier = 1f;
    }
}
