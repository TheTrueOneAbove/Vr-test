using UnityEngine;
using UnityEngine.Events;

namespace VRHorror
{
    /// <summary>
    /// Lives on the local XR rig. Applies the role to THIS player: speed multiplier, monster attack on/off,
    /// freeze when caught, and teleport to the spawn point when a round starts.
    /// </summary>
    public class LocalRoleController : MonoBehaviour
    {
        [SerializeField] GorillaLocomotion locomotion;
        [SerializeField] MonsterAttack monsterAttack;
        [SerializeField, Min(0.1f)] float runnerSpeed = 1f;
        [SerializeField, Min(0.1f)] float monsterSpeed = 1.35f;

        [Header("Events (hook up sfx / vignette / stinger)")]
        public UnityEvent onBecameMonster;
        public UnityEvent onBecameRunner;
        public UnityEvent onCaught;

        AsymmetricGameManager _mgr;
        bool _wasMonster, _wasCaught;

        void Start()
        {
            if (locomotion == null) locomotion = GetComponent<GorillaLocomotion>();
            _mgr = AsymmetricGameManager.Instance;
            if (_mgr == null) { Debug.LogError("No AsymmetricGameManager in scene."); enabled = false; return; }
            _mgr.Changed += Refresh;
            _mgr.RoundStarted += OnRoundStarted;
            Refresh();
        }

        void OnDestroy()
        {
            if (_mgr == null) return;
            _mgr.Changed -= Refresh;
            _mgr.RoundStarted -= OnRoundStarted;
        }

        void Refresh()
        {
            bool playing = _mgr.State == RoundState.Playing;
            bool participant = _mgr.IsParticipant(_mgr.LocalActor);
            bool monster = playing && participant && _mgr.LocalIsMonster;
            bool caught = playing && participant && _mgr.IsCaught(_mgr.LocalActor);

            locomotion.SpeedMultiplier = monster ? monsterSpeed : runnerSpeed;
            locomotion.Frozen = caught;
            if (monsterAttack != null) monsterAttack.enabled = monster;

            if (monster && !_wasMonster) onBecameMonster?.Invoke();
            if (!monster && _wasMonster) onBecameRunner?.Invoke();
            if (caught && !_wasCaught) onCaught?.Invoke();
            _wasMonster = monster;
            _wasCaught = caught;
        }

        void OnRoundStarted()
        {
            if (!_mgr.IsParticipant(_mgr.LocalActor)) return; // late joiner spectates until next round
            if (_mgr.TryGetSpawn(_mgr.LocalActor, out var pos, out var yaw))
                locomotion.TeleportTo(pos, yaw);
        }
    }
}
