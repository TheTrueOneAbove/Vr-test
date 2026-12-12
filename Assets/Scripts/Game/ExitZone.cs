using UnityEngine;
using UnityEngine.Events;

namespace VRHorror
{
    /// <summary>
    /// Put on the exit: a TRIGGER collider (Interactable layer) players run into to escape.
    /// 'blockers' are solid objects (Environment layer door, bars...) that are disabled once the exit unlocks.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class ExitZone : MonoBehaviour
    {
        [SerializeField] GameObject[] blockers;
        public UnityEvent onUnlocked;
        public UnityEvent onLocked;

        AsymmetricGameManager _mgr;
        bool _unlocked;
        float _lastRequest = -10f;

        void Start()
        {
            _mgr = AsymmetricGameManager.Instance;
            if (_mgr == null) return;
            _mgr.Changed += Refresh;
            Refresh();
        }

        void OnDestroy() { if (_mgr != null) _mgr.Changed -= Refresh; }

        void Refresh()
        {
            bool unlocked = _mgr.ExitUnlocked;
            foreach (var b in blockers) if (b != null) b.SetActive(!unlocked);
            if (unlocked && !_unlocked) onUnlocked?.Invoke();
            if (!unlocked && _unlocked) onLocked?.Invoke();
            _unlocked = unlocked;
        }

        void OnTriggerEnter(Collider other)
        {
            if (_mgr == null || !_unlocked || !_mgr.LocalIsActiveRunner) return;
            if (Time.time - _lastRequest < 0.5f) return;
            var rb = other.attachedRigidbody;
            if (rb == null || rb.GetComponent<GorillaLocomotion>() != GorillaLocomotion.Local) return;
            _lastRequest = Time.time;
            _mgr.RequestEscape();
        }
    }
}
