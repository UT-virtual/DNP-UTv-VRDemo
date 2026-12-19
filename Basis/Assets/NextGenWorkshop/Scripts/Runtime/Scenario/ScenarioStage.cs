using System.Collections.Generic;
using NextGenWorkshop.Audio;
using NextGenWorkshop.Presentation;
using UnityEngine;

namespace NextGenWorkshop.Scenario
{
    /// <summary>
    /// The scene side of the scenario. <see cref="ScenarioData"/> is an asset and cannot reference scene objects,
    /// so cues address speakers and objects through the bindings declared on those objects
    /// (<see cref="ScenarioSpeakerBinding"/>, <see cref="ScenarioObjectBinding"/>). The stage collects them from its
    /// scene once, when the scene has finished loading (the first call after that, or Start), inactive objects included; each binding lives in the prefab of the object it describes.
    /// <para>
    /// It also owns everything a cue or an interaction tool can leave behind: <see cref="StopTransient"/> silences lines
    /// and effects when playback is cut, and <see cref="ResetToBaseline"/> returns every bound object to its state at
    /// scene load (shown or hidden, local position and rotation) before the lasting effects of earlier steps are
    /// re-applied. An object moved by the pen therefore goes back when the step changes.
    /// </para>
    /// </summary>
    // Before the default order, so that the players reading IsLinePlaying in their Update (SePlayer) see this frame's value.
    [DefaultExecutionOrder(-10)]
    public sealed class ScenarioStage : MonoBehaviour
    {
        [Tooltip("Non-positional source for sound effects.")]
        [SerializeField] AudioSource _effects;

        [Tooltip("Master volume of the sound effects (SeCatalog). Without it the default master volume is used.")]
        [SerializeField] SeCatalog _catalog;

        [SerializeField] BannerView _banner;

        readonly struct Baseline
        {
            public readonly bool Active;
            public readonly Vector3 LocalPosition;
            public readonly Quaternion LocalRotation;

            public Baseline(GameObject target)
            {
                Active = target.activeSelf;
                target.transform.GetLocalPositionAndRotation(out LocalPosition, out LocalRotation);
            }
        }

        readonly Dictionary<GameObject, Baseline> _baselines = new();
        readonly List<IStageResettable> _resettables = new();
        readonly HashSet<string> _reportedMissing = new();
        readonly SeDucking _effectsDucking = new();
        ScenarioBindingSet _bindings;
        bool _linePlaying;

        /// <summary>
        /// Collects the bindings before any cue runs, so the baseline is the state at scene load. Awake is too early:
        /// the scene still counts as loading there and has no bindings to find.
        /// </summary>
        void Start()
        {
            EnsureBindings();
        }

        /// <summary>
        /// Updates <see cref="IsLinePlaying"/> once for the frame, and sets the effects (sound cues) to the catalog's master
        /// volume, lowered while a line plays (<see cref="SeDucking"/>).
        /// </summary>
        void Update()
        {
            _linePlaying = AnyVoicePlaying();
            if (_effects != null)
            {
                _effects.volume = SeCatalog.MasterVolumeOf(_catalog) * _effectsDucking.Step(_linePlaying, Time.unscaledDeltaTime);
            }
        }

        void OnDisable()
        {
            _effectsDucking.Reset();
        }

        public void ShowLine(ScenarioSpeaker speaker, string text, AudioClip voice)
        {
            if (!TryGetSpeaker(speaker, out ScenarioSpeakerBinding binding))
            {
                return;
            }
            if (binding.Subtitle != null)
            {
                binding.Subtitle.Show(speaker.ToDisplayName(), text);
            }
            if (voice != null && binding.Voice != null)
            {
                binding.Voice.Stop();
                binding.Voice.clip = voice;
                binding.Voice.Play();
                _linePlaying = true;
            }
        }

        /// <summary>
        /// True while any speaker's voice (narrator or scholar) is playing on this device. Worked out once a frame in
        /// <see cref="Update"/>, and changed at once when a line starts (<see cref="ShowLine"/>) or every voice is stopped
        /// (<see cref="StopTransient"/>), so a sound requested in the same frame sees it.
        /// </summary>
        public bool IsLinePlaying => _linePlaying;

        bool AnyVoicePlaying()
        {
            EnsureBindings();
            foreach (ScenarioSpeakerBinding binding in Bindings.Speakers.Values)
            {
                if (binding != null && binding.Voice != null && binding.Voice.isPlaying)
                {
                    return true;
                }
            }
            return false;
        }

        public void EndLine(ScenarioSpeaker speaker)
        {
            if (TryGetSpeaker(speaker, out ScenarioSpeakerBinding binding) && binding.Subtitle != null)
            {
                binding.Subtitle.Hide();
            }
        }

        public void PlayEffect(AudioClip clip, float volume)
        {
            if (clip != null && _effects != null)
            {
                _effects.PlayOneShot(clip, volume);
            }
        }

        public void SetObjectActive(string key, bool active)
        {
            if (TryGetObject(key, out GameObject target))
            {
                target.SetActive(active);
            }
        }

        /// <summary>
        /// The scene object bound to <paramref name="key"/>, for cues and interaction tools. A missing key is reported
        /// once as a warning.
        /// </summary>
        public bool TryGetObject(string key, out GameObject target)
        {
            EnsureBindings();
            if (Bindings.TryGetObject(key, out target) && target != null)
            {
                return true;
            }
            ReportMissing("object:" + key, $"キー「{key}」のオブジェクト（ScenarioObjectBinding）がシーンにありません。");
            return false;
        }

        public void SetBanner(bool visible, string text, float fadeSeconds)
        {
            if (_banner == null)
            {
                ReportMissing("banner", "バナー表示が割り当てられていません。");
                return;
            }
            if (visible)
            {
                _banner.Show(text, fadeSeconds);
            }
            else
            {
                _banner.Hide(fadeSeconds);
            }
        }

        /// <summary>Stops voices and effects and hides subtitles. Called when playback of a step is cut.</summary>
        public void StopTransient()
        {
            EnsureBindings();
            foreach (ScenarioSpeakerBinding binding in Bindings.Speakers.Values)
            {
                if (binding == null) continue;
                if (binding.Voice != null) binding.Voice.Stop();
                if (binding.Subtitle != null) binding.Subtitle.Hide();
            }
            _linePlaying = false;
            if (_effects != null)
            {
                _effects.Stop();
            }
        }

        /// <summary>
        /// Returns every bound object to its state at scene load: shown or hidden, local position and rotation, then the
        /// state its <see cref="IStageResettable"/> components keep (such as a statue's version).
        /// </summary>
        public void ResetToBaseline()
        {
            EnsureBindings();
            foreach (KeyValuePair<GameObject, Baseline> pair in _baselines)
            {
                if (pair.Key == null)
                {
                    continue;
                }
                pair.Key.transform.SetLocalPositionAndRotation(pair.Value.LocalPosition, pair.Value.LocalRotation);
                pair.Key.SetActive(pair.Value.Active);
            }
            foreach (IStageResettable resettable in _resettables)
            {
                if (resettable is Object unityObject && unityObject == null)
                {
                    continue;
                }
                try
                {
                    resettable.ResetToBaseline();
                }
                catch (System.Exception exception)
                {
                    Debug.LogException(exception, this);
                }
            }
            if (_banner != null)
            {
                _banner.Hide(0f);
            }
        }

        /// <summary>The collected bindings; empty until the scene has finished loading.</summary>
        ScenarioBindingSet Bindings => _bindings ?? ScenarioBindingSet.Empty;

        /// <summary>
        /// Collects the bindings and records the baseline the first time the scene is loaded and anything needs them.
        /// While the scene is still loading nothing is kept, so a later call collects them.
        /// </summary>
        void EnsureBindings()
        {
            if (_bindings != null || !gameObject.scene.isLoaded)
            {
                return;
            }
            _bindings = ScenarioBindingSet.Collect(gameObject.scene);
            foreach (string problem in _bindings.Problems)
            {
                Debug.LogError("[NextGenWorkshop] " + problem, this);
            }
            foreach (GameObject target in _bindings.Objects.Values)
            {
                if (target != null && !_baselines.ContainsKey(target))
                {
                    _baselines.Add(target, new Baseline(target));
                    _resettables.AddRange(target.GetComponents<IStageResettable>());
                }
            }
        }

        bool TryGetSpeaker(ScenarioSpeaker speaker, out ScenarioSpeakerBinding binding)
        {
            EnsureBindings();
            if (Bindings.TryGetSpeaker(speaker, out binding) && binding != null)
            {
                return true;
            }
            ReportMissing("speaker:" + speaker, $"話者 {speaker} の割り当て（ScenarioSpeakerBinding）がシーンにありません。");
            return false;
        }

        void ReportMissing(string id, string message)
        {
            if (_reportedMissing.Add(id))
            {
                Debug.LogWarning("[NextGenWorkshop] " + message, this);
            }
        }
    }
}
