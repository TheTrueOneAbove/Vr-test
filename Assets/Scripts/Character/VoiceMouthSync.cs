using Photon.Pun;
using UnityEngine;
using UnityEngine.XR;
#if PHOTON_VOICE_DEFINED
using Photon.Voice.PUN;
#endif

namespace VRHorror
{
    /// <summary>
    /// Sits on the NetworkAvatar root (next to NetworkAvatar). Add it to the PhotonView's Observed Components.
    ///
    /// Owner : mic level (Photon Voice Recorder) -> MouthOpen, Quest controller input -> 6 finger curls.
    /// Remote: fingers/dents/wounds/tongue arrive as 16 bytes per tick. The mouth uses the loudness of the
    ///         voice that is actually being PLAYED (ProximityVoice.RawRms) so it matches the audio, and falls
    ///         back to the networked mouth byte when no speaker is found.
    ///
    /// Limit: Recorder.LevelMeter peaks are a half-second window, so the OWNER's own mouth lags on release.
    /// Remotes use the playback RMS, which is tight.
    /// </summary>
    [RequireComponent(typeof(PhotonView))]
    public class VoiceMouthSync : MonoBehaviourPun, IPunObservable
    {
        [SerializeField] BearApeSurvivorBuilder builder;
        [SerializeField] ProximityVoice speaker;

        [Header("Mic noise gate (owner)")]
        [SerializeField] float micGate = 0.02f;
        [SerializeField] float micFull = 0.30f;
        [Header("Playback gate (remote)")]
        [SerializeField] float rmsGate = 0.012f;
        [SerializeField] float rmsFull = 0.16f;
        [Header("Smoothing (1/s)")]
        [SerializeField] float attack = 40f;
        [SerializeField] float release = 14f;
        [Header("Debug")]
        [SerializeField] float debugLevel;

        const int Len = 16;
        readonly float[] _fingerOut = new float[6];
        float _mouth, _netMouth;
        InputDevice _left, _right;
        float _nextDevice;

        public void Init(BearApeSurvivorBuilder b, ProximityVoice p) { builder = b; speaker = p; }

        void Start()
        {
            if (builder == null) builder = GetComponentInChildren<BearApeSurvivorBuilder>();
            if (speaker == null) speaker = GetComponentInChildren<ProximityVoice>();
            if (photonView.IsMine)
            {
                builder.SetHeadVisible(false);
                var gm = AsymmetricGameManager.Instance;
                if (gm != null) gm.RoundStarted += builder.ResetDamage;
            }
        }

        void OnDestroy()
        {
            var gm = AsymmetricGameManager.Instance;
            if (gm != null && builder != null) gm.RoundStarted -= builder.ResetDamage;
        }

        void Update()
        {
            if (builder == null) return;
            float dt = Time.deltaTime;
            float level;
            if (photonView.IsMine)
            {
                level = Mathf.InverseLerp(micGate, micFull, ReadMicPeak());
                ReadFingers();
                for (int i = 0; i < 6; i++) builder.SetFingerTarget(i, _fingerOut[i]);
            }
            else
            {
                level = speaker != null ? Mathf.InverseLerp(rmsGate, rmsFull, speaker.RawRms) : _netMouth;
            }
            level = Mathf.Pow(level, 0.7f);
            _mouth = Mathf.Lerp(_mouth, level, 1f - Mathf.Exp(-(level > _mouth ? attack : release) * dt));
            debugLevel = _mouth;
            builder.SetMouthOpen01(_mouth);
        }

        float ReadMicPeak()
        {
#if PHOTON_VOICE_DEFINED
            var view = GetComponent<PhotonVoiceView>();
            var rec = view != null ? view.RecorderInUse : null;
            if (rec == null || !rec.TransmitEnabled) return 0f;
            var lm = rec.LevelMeter;              // null until recording has started
            return lm != null ? lm.CurrentPeakAmp : 0f;
#else
            return 0f;
#endif
        }

        void ReadFingers()
        {
            if (Time.unscaledTime > _nextDevice)
            {
                _nextDevice = Time.unscaledTime + 1f;
                if (!_left.isValid) _left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                if (!_right.isValid) _right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            }
            Hand(_left, 0);
            Hand(_right, 3);
        }

        // Quest has no thumb-rest usage in CommonUsages: any thumb touch (A/B/X/Y or stick) = thumb down.
        void Hand(InputDevice d, int o)
        {
            if (!d.isValid) { _fingerOut[o] = _fingerOut[o + 1] = _fingerOut[o + 2] = 0f; return; }
            bool thumb = false, t;
            if (d.TryGetFeatureValue(CommonUsages.primaryTouch, out t)) thumb |= t;
            if (d.TryGetFeatureValue(CommonUsages.secondaryTouch, out t)) thumb |= t;
            if (d.TryGetFeatureValue(CommonUsages.primary2DAxisTouch, out t)) thumb |= t;
            float trig, grip;
            d.TryGetFeatureValue(CommonUsages.trigger, out trig);
            d.TryGetFeatureValue(CommonUsages.grip, out grip);
            _fingerOut[o] = thumb ? 1f : 0f; _fingerOut[o + 1] = trig; _fingerOut[o + 2] = grip;
        }

        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (stream.IsWriting)
            {
                var b = new byte[Len];   // fresh array: UnreliableOnChange compares by reference
                b[0] = (byte)(_mouth * 255f);
                for (int i = 0; i < 6; i++) b[1 + i] = (byte)(_fingerOut[i] * 255f);
                for (int i = 0; i < 6; i++) b[7 + i] = (byte)(builder.GetDent(i) * 255f);
                b[13] = (byte)builder.WoundMask;
                b[14] = (byte)(builder.TongueVisible ? 1 : 0);
                stream.SendNext(b);
            }
            else if (stream.ReceiveNext() is byte[] r && r.Length >= Len)
            {
                _netMouth = r[0] / 255f;
                for (int i = 0; i < 6; i++) builder.SetFingerTarget(i, r[1 + i] / 255f);
                for (int i = 0; i < 6; i++) builder.SetDent(i, r[7 + i] / 255f);
                builder.SetWoundMask(r[13]);
                builder.SetTongueVisible(r[14] != 0);
            }
        }

        // ---- cosmetics + damage entry points (call from anywhere) ----
        public void SetGoofyTongue(bool on) { if (photonView.IsMine) builder.SetTongueVisible(on); }

        /// <summary>Monster slam / throw. Safe to call from any client; the victim's owner applies it.</summary>
        public void SendHit(Vector3 worldPoint, float impact01)
        {
            if (photonView.IsMine) builder.ApplyHit(worldPoint, impact01);
            else photonView.RPC(nameof(RPC_Hit), photonView.Owner, worldPoint, impact01);
        }

        [PunRPC] void RPC_Hit(Vector3 p, float impact) { builder.ApplyHit(p, Mathf.Clamp01(impact)); }
    }
}
