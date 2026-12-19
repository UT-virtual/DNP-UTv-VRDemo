using System;
using System.Collections.Generic;
using Basis.Scripts.Device_Management.Devices;
using Basis.Scripts.TransformBinders.BoneControl;
using NextGenWorkshop.Interaction;
using UnityEngine;

namespace NextGenWorkshop.Pen
{
    /// <summary>
    /// Operates the local player's pen and is the one source of pen input for the tools.
    /// <list type="bullet">
    /// <item>Grabbing and holding are Basis's pickup: grip near the pen with either hand, and it keeps the hand-to-pen
    /// offset; letting go leaves it floating there. This class only follows which hand holds it.</item>
    /// <item>While held: the holding hand's trigger counts as pressed (unless the press began on a menu or panel), and
    /// the right thumbstick up/down extends and shortens the pen. In select mode it changes the selection radius and
    /// the length follows the radius; in the other modes it sets the length directly.</item>
    /// <item>The mode comes from the main menu or from the holding hand's mode button (A/X), which steps to the next
    /// mode (<see cref="PenModeSelection"/>).</item>
    /// </list>
    /// <see cref="SpatialPenSync"/> hands it the pen of the local role with <see cref="Bind"/>.
    /// Tools read <see cref="IsTriggerHeld"/>, <see cref="TipPosition"/>, <see cref="Radius"/> and <see cref="Mode"/>,
    /// or listen to <see cref="TriggerPressed"/> / <see cref="TriggerReleased"/>; they act only while
    /// <see cref="Mode"/> matches the mode their part needs.
    /// </summary>
    public sealed class SpatialPenController : MonoBehaviour
    {
        const float TriggerPressThreshold = 0.6f;
        const float TriggerReleaseThreshold = 0.4f;

        [Tooltip("Seconds of a full thumbstick push to go from the smallest to the largest selection radius.")]
        [SerializeField, Min(0.1f)] float _radiusFullRangeSeconds = 1.5f;

        [Tooltip("Seconds of a full thumbstick push to go from the shortest to the longest pen, in the modes other than select.")]
        [SerializeField, Min(0.1f)] float _extensionFullRangeSeconds = 1.5f;

        // Hands currently holding the pen, oldest first. Handing it over can briefly overlap two hands.
        readonly List<BasisInput> _holders = new();
        SpatialPenView _view;
        float _radius = PenGeometry.DefaultSelectRadius;
        float _extension;
        bool _triggerDown;
        bool _triggerIgnoredUntilRelease;
        // Starts true so a button already down when the pen is grabbed does not switch the mode.
        bool _modeButtonWasDown = true;

        /// <summary>The pen this device operates, or null while the local player has no role.</summary>
        public SpatialPenView View => _view;

        public PenMode Mode => PenModeSelection.Current;
        public bool IsHeld => _holders.Count > 0;

        /// <summary>The input holding the pen (the latest grab), or null.</summary>
        public BasisInput Holder => _holders.Count > 0 ? _holders[_holders.Count - 1] : null;

        /// <summary>
        /// The hand that grabbed the pen most recently. It stays after the pen is released and does not change on
        /// grabs that are not made with a hand (desktop). Right until the first grab, so the free hand starts as the left.
        /// </summary>
        public HandSide LastGrabHand { get; private set; } = HandSide.Right;

        /// <summary>Raised when <see cref="LastGrabHand"/> changes.</summary>
        public event Action<HandSide> LastGrabHandChanged;

        /// <summary>The pen is held and its trigger is down. This is the pen's "press" for every tool.</summary>
        public bool IsTriggerHeld => IsHeld && _triggerDown;

        public float Radius => _radius;

        /// <summary>World position of the tip, the centre of the selection sphere.</summary>
        public Vector3 TipPosition => _view != null ? _view.TipPosition : Vector3.zero;

        /// <summary>World position of the eraser sphere at the butt (radius <see cref="PenGeometry.EraserRadius"/>).</summary>
        public Vector3 EraserPosition => _view != null ? _view.EraserPosition : Vector3.zero;

        public event Action TriggerPressed;
        public event Action TriggerReleased;

        public PenState CurrentState => new()
        {
            Mode = Mode,
            Radius = _radius,
            Extension = _extension,
            IsHeld = IsHeld,
            IsTriggerHeld = IsTriggerHeld,
        };

        /// <summary>Makes <paramref name="view"/> the local pen (null when the local player has no role).</summary>
        public void Bind(SpatialPenView view)
        {
            if (_view == view)
            {
                return;
            }
            if (_view != null)
            {
                _view.Grabbed -= HandleGrabbed;
                _view.Released -= HandleReleased;
                _view.SetGrabbableLocally(false);
            }
            _holders.Clear();
            SetTriggerDown(false);
            _view = view;
            if (_view != null)
            {
                _view.Grabbed += HandleGrabbed;
                _view.Released += HandleReleased;
                _view.SetGrabbableLocally(true);
            }
            ShowState();
        }

        /// <summary>
        /// Prepares the pen for the next visitor: lets go of it, puts it back at its starting position, and returns the
        /// mode, the selection radius and the pen length to their defaults.
        /// </summary>
        public void ResetForNextVisitor()
        {
            _radius = PenGeometry.DefaultSelectRadius;
            _extension = 0f;
            PenModeSelection.Select(PenModeSelection.Default);
            if (_view != null)
            {
                _view.ReturnToStart();
            }
            ShowState();
        }

        void OnEnable()
        {
            PenModeSelection.Changed += HandleModeChanged;
        }

        void OnDisable()
        {
            PenModeSelection.Changed -= HandleModeChanged;
            SetTriggerDown(false);
        }

        void OnDestroy() => Bind(null);

        void Update()
        {
            if (_view == null)
            {
                return;
            }
            PenInputFrame input = PenInputReader.Read(Holder);
            UpdateModeButton(input);
            UpdateTrigger(input);
            if (IsHeld)
            {
                UpdateLength(input.StickY);
            }
            ShowState();
        }

        void UpdateLength(float stickY)
        {
            if (Mode == PenMode.Select)
            {
                _radius = PenGeometry.AdjustRadius(_radius, stickY, Time.deltaTime, _radiusFullRangeSeconds);
            }
            else
            {
                _extension = PenGeometry.AdjustExtension(_extension, stickY, Time.deltaTime, _extensionFullRangeSeconds);
            }
        }

        /// <summary>
        /// A press of the mode button while the pen is held steps to the next mode. The button has to be released
        /// after grabbing first, so a press that began before the grab does not count.
        /// </summary>
        void UpdateModeButton(PenInputFrame input)
        {
            if (!IsHeld)
            {
                _modeButtonWasDown = true;
                return;
            }
            if (input.ModeButton && !_modeButtonWasDown)
            {
                PenModeSelection.SelectNext();
            }
            _modeButtonWasDown = input.ModeButton;
        }

        void HandleGrabbed(BasisInput input)
        {
            if (input == null)
            {
                return;
            }
            if (!_holders.Contains(input))
            {
                _holders.Add(input);
            }
            if (input.TryGetRole(out BasisBoneTrackedRole role) && HandSideExtensions.TryFromRole(role, out HandSide hand)
                && hand != LastGrabHand)
            {
                LastGrabHand = hand;
                LastGrabHandChanged?.Invoke(hand);
            }
        }

        void HandleReleased(BasisInput input)
        {
            _holders.Remove(input);
            if (!IsHeld)
            {
                _triggerIgnoredUntilRelease = false;
                SetTriggerDown(false);
            }
        }

        /// <summary>
        /// The trigger is read with hysteresis so a half-pressed trigger does not flicker. A press that begins while
        /// the laser is on a menu or panel belongs to that UI and is ignored until released; a press that is already
        /// running continues even if the laser crosses a panel, so a stroke is not cut.
        /// </summary>
        void UpdateTrigger(PenInputFrame input)
        {
            if (!IsHeld)
            {
                _triggerIgnoredUntilRelease = false;
                SetTriggerDown(false);
                return;
            }
            if (_triggerDown)
            {
                if (input.Trigger < TriggerReleaseThreshold)
                {
                    SetTriggerDown(false);
                }
                return;
            }
            if (input.Trigger < TriggerReleaseThreshold)
            {
                _triggerIgnoredUntilRelease = false;
                return;
            }
            if (input.Trigger < TriggerPressThreshold || _triggerIgnoredUntilRelease)
            {
                return;
            }
            if (input.PointingAtUI)
            {
                _triggerIgnoredUntilRelease = true;
                return;
            }
            SetTriggerDown(true);
        }

        void SetTriggerDown(bool down)
        {
            if (_triggerDown == down)
            {
                return;
            }
            _triggerDown = down;
            if (down)
            {
                TriggerPressed?.Invoke();
            }
            else
            {
                TriggerReleased?.Invoke();
            }
        }

        void HandleModeChanged(PenMode mode)
        {
            // Switching modes ends any press, so a tool never sees a press that spans two modes.
            SetTriggerDown(false);
            _triggerIgnoredUntilRelease = true;
            ShowState();
        }

        void ShowState()
        {
            if (_view != null)
            {
                _view.ShowState(CurrentState);
            }
        }
    }
}
