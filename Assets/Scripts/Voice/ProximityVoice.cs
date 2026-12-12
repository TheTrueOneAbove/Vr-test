using Photon.Pun;
using UnityEngine;

namespace VRHorror
{
    /// <summary>
    /// Receiver-side voice shaping. Put on the SAME GameObject as the Photon Voice "Speaker" + AudioSource
    /// (a child of the avatar's head). It only uses Unity audio APIs, so it does not depend on Photon Voice
    /// class names. Must be the FIRST audio component on the object so OnAudioFilterRead sees the raw voice.
    ///
    ///  * Proximity : 3D audio, linear rolloff, silent beyond maxDistance.
    ///  * Scream    : loud voices (measured RMS of the incoming stream) travel further and distort.
    ///  * Radio     : while a RUNNER holds the radio button, other RUNNERS hear them anywhere (2D),
    ///                band-passed + distorted. The monster never hears the radio.
    ///  * Occlusion : voices behind Environment geometry get muffled (low-pass).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    [RequireComponent(typeof(AudioLowPassFilter))]
    [RequireComponent(typeof(AudioHighPassFilter))]
    [RequireComponent(typeof(AudioDistortionFilter))]
    public class ProximityVoice : MonoBehaviour
    {
        [Header("Proximity")]
        [SerializeField] float minDistance = 1.5f;
        [SerializeField] float maxDistance = 14f;

        [Header("Scream (louder voice = longer range)")]
        [Tooltip("RMS of the incoming voice where the scream effect starts / is full. Watch 'Current Rms' while shouting and tune.")]
        [SerializeField] float screamStartRms = 0.12f;
        [SerializeField] float screamFullRms = 0.35f;
        [SerializeField] float screamMaxDistance = 40f;
        [SerializeField, Range(0f, 1f)] float screamDistortion = 0.45f;
        [SerializeField] float levelRelease = 1.5f;

        [Header("Radio (runner <-> runner)")]
        [SerializeField] float radioHighPassHz = 600f;
        [SerializeField] float radioLowPassHz = 3200f;
        [SerializeField, Range(0f, 1f)] float radioDistortion = 0.35f;

        [Header("Occlusion")]
        [Tooltip("Environment layer. Leave at Nothing to disable.")]
        [SerializeField] LayerMask occlusionMask;
        [SerializeField] float occludedCutoffHz = 900f;

        [Header("Debug")]
        [SerializeField] float currentRms;

        AudioSource _src;
        AudioLowPassFilter _lp;
        AudioHighPassFilter _hp;
        AudioDistortionFilter _dist;
        NetworkAvatar _avatar;
        volatile float _rmsRaw;   // written on the audio thread
        float _level;

        /// <summary>Loudness of the voice being played right now (audio thread value). Drives lip-sync.</summary>
        public float RawRms => _rmsRaw;

        void Awake()
        {
            _src = GetComponent<AudioSource>();
            _lp = GetComponent<AudioLowPassFilter>();
            _hp = GetComponent<AudioHighPassFilter>();
            _dist = GetComponent<AudioDistortionFilter>();
            _avatar = GetComponentInParent<NetworkAvatar>();

            _src.spatialBlend = 1f;
            _src.rolloffMode = AudioRolloffMode.Linear;
            _src.minDistance = minDistance;
            _src.maxDistance = maxDistance;
            _src.dopplerLevel = 0f;
            _src.playOnAwake = false;
            _lp.cutoffFrequency = 22000f;
            _hp.cutoffFrequency = 10f;
            _dist.distortionLevel = 0f;
        }

        // Audio thread: measure loudness of the raw decoded voice (before 3D attenuation).
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (data.Length == 0) return;
            double sum = 0;
            for (int i = 0; i < data.Length; i++) sum += data[i] * data[i];
            _rmsRaw = (float)System.Math.Sqrt(sum / data.Length);
        }

        void Update()
        {
            if (_avatar == null || _avatar.photonView.IsMine) return;   // never play our own voice back
            var listener = GorillaLocomotion.Local != null ? GorillaLocomotion.Local.Head : null;
            if (listener == null) return;

            // --- loudness -> scream factor (fast attack, slow release) ---
            float raw = _rmsRaw;
            _level = raw > _level ? raw : Mathf.MoveTowards(_level, raw, levelRelease * Time.deltaTime);
            currentRms = _level;
            float scream = Mathf.InverseLerp(screamStartRms, screamFullRms, _level);

            // --- radio only between two active runners ---
            bool radio = false;
            var mgr = AsymmetricGameManager.Instance;
            if (_avatar.RadioActive && mgr != null && mgr.State == RoundState.Playing)
                radio = mgr.IsActiveRunner(_avatar.ActorNumber) && mgr.IsActiveRunner(PhotonNetwork.LocalPlayer.ActorNumber);

            _src.minDistance = minDistance;
            _src.maxDistance = Mathf.Lerp(maxDistance, screamMaxDistance, scream);
            _src.spatialBlend = Mathf.MoveTowards(_src.spatialBlend, radio ? 0f : 1f, 6f * Time.deltaTime);

            float lp = 22000f, hp = 10f, dist = 0f;
            if (radio)
            {
                lp = radioLowPassHz; hp = radioHighPassHz; dist = radioDistortion;
            }
            else if (occlusionMask.value != 0 &&
                     Physics.Linecast(listener.position, transform.position, occlusionMask, QueryTriggerInteraction.Ignore))
            {
                lp = occludedCutoffHz;
            }
            dist = Mathf.Max(dist, scream * screamDistortion);

            float k = 1f - Mathf.Exp(-12f * Time.deltaTime);
            _lp.cutoffFrequency = Mathf.Lerp(_lp.cutoffFrequency, lp, k);
            _hp.cutoffFrequency = Mathf.Lerp(_hp.cutoffFrequency, hp, k);
            _dist.distortionLevel = Mathf.Lerp(_dist.distortionLevel, dist, k);
        }
    }
}
