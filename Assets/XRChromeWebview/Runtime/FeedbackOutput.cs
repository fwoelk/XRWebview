using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR.Haptics;
using UnityEngine.InputSystem.XR;

namespace XRChromeWebview
{
    /// <summary>
    /// Plays <see cref="FeedbackCues"/>: a haptic impulse on the right controller and a sound generated at startup (no audio assets),
    /// positioned where the cue happened. Strengths, durations and volume are adjustable in the Inspector. Created on demand by
    /// <see cref="Instance"/> when none is in the scene; add it to a scene object to change the values.
    /// </summary>
    public sealed class FeedbackOutput : MonoBehaviour
    {
        [Header("Haptics (amplitude 0..1, duration in seconds)")]
        [SerializeField] Vector2 tick = new Vector2(0.1f, 0.02f);
        [SerializeField] Vector2 click = new Vector2(0.6f, 0.04f);
        [SerializeField] Vector2 grab = new Vector2(0.35f, 0.06f);

        [Header("Sounds")]
        [Range(0f, 1f)] [SerializeField] float volume = 0.4f;

        const int SampleRate = 24000;
        const int SourceCount = 4;

        static FeedbackOutput instance;

        AudioClip clickClip, grabClip, releaseClip;
        AudioSource[] sources;
        int nextSource;

        public static FeedbackOutput Instance
        {
            get
            {
                if (instance == null) instance = FindFirstObjectByType<FeedbackOutput>();
                if (instance == null) instance = new GameObject("FeedbackOutput").AddComponent<FeedbackOutput>();
                return instance;
            }
        }

        void Awake()
        {
            if (instance == null) instance = this;
            clickClip = Tone("click", 1800f, 1200f, 0.035f);
            grabClip = Tone("grab", 500f, 800f, 0.09f);
            releaseClip = Tone("release", 800f, 450f, 0.09f);
            sources = new AudioSource[SourceCount];
            for (int i = 0; i < SourceCount; i++)
            {
                var go = new GameObject("FeedbackSource" + i);
                go.transform.SetParent(transform, false);
                var source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 1f;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 0.5f;
                source.maxDistance = 20f;
                sources[i] = source;
            }
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        /// <summary>Fires the haptic on the right controller and the sound at <paramref name="worldPosition"/>.</summary>
        public void Play(FeedbackCues cues, Vector3 worldPosition)
        {
            var impulse = cues.Haptic == HapticCue.Tick ? tick : cues.Haptic == HapticCue.Click ? click : grab;
            if (cues.Haptic != HapticCue.None && XRController.rightHand is XRControllerWithRumble rumble)
                rumble.SendImpulse(impulse.x, impulse.y);

            var clip = cues.Sound == SoundCue.Click ? clickClip : cues.Sound == SoundCue.Grab ? grabClip : cues.Sound == SoundCue.Release ? releaseClip : null;
            if (clip == null) return;
            var source = sources[nextSource++ % SourceCount];
            source.transform.position = worldPosition;
            source.PlayOneShot(clip, volume);
        }

        // A short decaying sine sweeping from f0 to f1 Hz.
        static AudioClip Tone(string name, float f0, float f1, float seconds)
        {
            int n = Mathf.CeilToInt(SampleRate * seconds);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                phase += 2f * Mathf.PI * Mathf.Lerp(f0, f1, t) / SampleRate;
                float envelope = Mathf.Min(1f, i / 48f) * (1f - t) * (1f - t);
                data[i] = Mathf.Sin(phase) * envelope;
            }
            var clip = AudioClip.Create(name, n, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
