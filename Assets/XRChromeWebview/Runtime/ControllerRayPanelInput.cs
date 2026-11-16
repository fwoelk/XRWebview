using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

namespace XRChromeWebview
{
    /// <summary>
    /// Drives a <see cref="BrowserPanel"/> from one XRI controller ray (Near-Far Interactor): where the ray ends on the Panel
    /// becomes the Pointer, a right trigger tap clicks, holding the trigger and moving the ray is a mouse drag, holding the grip grabs and scrolls the page,
    /// and the right thumbstick scrolls too. Buttons are read from own actions so they do not depend on the sample's
    /// interactor bindings. Calls the Backend pointer methods directly.
    /// </summary>
    public sealed class ControllerRayPanelInput : MonoBehaviour, IPanelPointerSource
    {
        [SerializeField] BrowserPanel panel;
        [SerializeField] NearFarInteractor interactor;
        // Usage paths, as in the sample's input actions: the OpenXR Touch layouts name these controls differently.
        [SerializeField] InputAction selectAction = new InputAction("Panel Select", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
        [SerializeField] InputAction grabAction = new InputAction("Panel Grab", InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
        [SerializeField] InputAction scrollAction = new InputAction("Panel Scroll", InputActionType.Value, "<XRController>{RightHand}/{Primary2DAxis}", expectedControlType: "Vector2");
        readonly InputAction backAction = new InputAction("Panel Back", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
        [Tooltip("Page pixels per second at full thumbstick deflection.")]
        [SerializeField] float scrollPixelsPerSecond = 1200f;
        [SerializeField] float scrollDeadzone = 0.2f;
        [Tooltip("Length of the Controller ray in meters, for the hit test and for the visible ray.")]
        [SerializeField] float rayLength = 30f;

        readonly ControllerRayPointer pointer = new ControllerRayPointer();
        readonly FeedbackCueTracker cueTracker = new FeedbackCueTracker();
        PanelReticle reticle;
        bool rayWasOnPanel;

        bool IPanelPointerSource.Select => selectAction.IsPressed();
        bool IPanelPointerSource.BackPressedThisFrame => backAction.WasPressedThisFrame();
        bool IPanelPointerSource.TryGetPoint(out Vector3 world) => TryRayEnd(out world);

        void Awake()
        {
            if (interactor == null) interactor = GetComponent<NearFarInteractor>();
            // Also the analog grip, in case a controller profile does not map the GripButton usage.
            grabAction.AddBinding("<XRController>{RightHand}/grip");
        }

        void Start()
        {
            if (interactor == null) return;
            if (interactor.farInteractionCaster is CurveInteractionCaster caster) caster.castDistance = rayLength;
            var visual = interactor.GetComponentInChildren<CurveVisualController>(true);
            if (visual == null && interactor.transform.parent != null) visual = interactor.transform.parent.GetComponentInChildren<CurveVisualController>(true);
            if (visual != null)
            {
                visual.maxVisualCurveDistance = rayLength;
                visual.restingVisualLineLength = rayLength;
            }
        }

        void OnEnable()
        {
            selectAction.Enable();
            grabAction.Enable();
            scrollAction.Enable();
            backAction.Enable();
            if (panel != null) panel.AddPointerSource(this);
        }

        void OnDisable()
        {
            selectAction.Disable();
            grabAction.Disable();
            scrollAction.Disable();
            backAction.Disable();
            if (panel != null) panel.RemovePointerSource(this);
            if (reticle != null) reticle.Hide(this);
            if (panel != null) panel.PointerOver = false;
        }

        /// <summary>Where the Controller ray's curve ends. The interactor reports an end point only for XRI interactables and UI, so the Panel carries an <see cref="UnityEngine.XR.Interaction.Toolkit.Interactables.XRSimpleInteractable"/> (added by <see cref="PanelToolbar"/>).</summary>
        bool TryRayEnd(out Vector3 end)
        {
            end = default;
            return interactor != null && interactor.TryGetCurveEndPoint(out end) != EndPointType.None;
        }

        void Update()
        {
            if (panel == null || interactor == null) return;
            if (!panel.TryGetConnectedBackend(out var backend)) return;

            // The interactor's own curve end point, not a straight ray: the visible ray and reticle follow the curve.
            Vector2 uv = default;
            bool hit = TryRayEnd(out var end)
                && PanelInputMapping.TryPanelUv(panel.transform.InverseTransformPoint(end), out uv);

            var step = pointer.Step(hit, uv, selectAction.IsPressed(), grabAction.IsPressed(), Time.deltaTime);
            if (step.Down) { backend.PointerDown(step.PressUv, PointerButton.Left); panel.NotifyPagePressed(); }
            if (step.Move) backend.PointerMove(step.Uv);
            if (step.Up) backend.PointerUp(step.Uv, PointerButton.Left);
            if (step.Drag != Vector2.zero) backend.Scroll(step.Uv, PanelInputMapping.DragScroll(step.Drag, panel.ViewportSize));

            if (reticle == null) reticle = PanelReticle.GetOrCreate(panel.transform, panel.GetComponent<Renderer>().sharedMaterial);
            // Only write the Panel's Pointer state while the ray is (or just was) on the Panel.
            if (hit || rayWasOnPanel)
            {
                panel.PointerOver = hit;
                panel.PointerState = pointer.Current;
            }
            rayWasOnPanel = hit;
            var cues = cueTracker.Step(hit, pointer.Current, panel.Hover);
            if (cues.Haptic != HapticCue.None || cues.Sound != SoundCue.None) FeedbackOutput.Instance.Play(cues, end);
            if (hit) reticle.Show(this, uv, PointerFeedback.Reticle(pointer.Current, panel.Hover));
            else reticle.Hide(this);

            if (hit && !pointer.Pressed)
            {
                var delta = PanelInputMapping.ThumbstickScroll(scrollAction.ReadValue<Vector2>(), scrollDeadzone, scrollPixelsPerSecond, Time.deltaTime);
                if (delta != Vector2.zero) backend.Scroll(step.Uv, delta);
            }
        }
    }
}
