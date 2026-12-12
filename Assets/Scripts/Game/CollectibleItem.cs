using UnityEngine;

namespace VRHorror
{
    /// <summary>
    /// Scene item with a TRIGGER collider on the Interactable layer. No PhotonView needed:
    /// the runner's client asks the master (by itemIndex) and the collected state comes back through
    /// room properties, so late joiners see the right state.
    /// Give every item in the scene a UNIQUE itemIndex (0..62). Have more items than itemsRequired.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class CollectibleItem : MonoBehaviour
    {
        [SerializeField, Range(0, 62)] int itemIndex;
        [Tooltip("Child object holding the mesh/light. Hidden once collected (this object stays active).")]
        [SerializeField] GameObject visual;
        [SerializeField] AudioSource pickupSound;

        AsymmetricGameManager _mgr;
        Collider _col;
        bool _collected;
        float _lastRequest = -10f;

        void Start()
        {
            _col = GetComponent<Collider>();
            _mgr = AsymmetricGameManager.Instance;
            if (_mgr == null) return;
            _mgr.Changed += Refresh;
            Refresh();
        }

        void OnDestroy() { if (_mgr != null) _mgr.Changed -= Refresh; }

        void Refresh()
        {
            bool nowCollected = _mgr.State != RoundState.Waiting && _mgr.IsItemCollected(itemIndex);
            if (nowCollected && !_collected && pickupSound != null) pickupSound.Play();
            _collected = nowCollected;
            if (visual != null) visual.SetActive(!_collected);
            _col.enabled = !_collected;
        }

        void OnTriggerEnter(Collider other)
        {
            if (_mgr == null || _collected || !_mgr.LocalIsActiveRunner) return;
            if (Time.time - _lastRequest < 0.5f) return;

            var rb = other.attachedRigidbody;
            if (rb == null || rb.GetComponent<GorillaLocomotion>() != GorillaLocomotion.Local) return; // only OUR rig

            _lastRequest = Time.time;
            _mgr.RequestCollect(itemIndex);
        }
    }
}
