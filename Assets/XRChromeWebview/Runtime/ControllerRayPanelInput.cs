using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace XRChromeWebview
{
    /// <summary>
    /// Drives a <see cref="BrowserPanel"/> from one XRI controller ray (Near-Far Interactor): the ray is cast against the Panel's collider,
    /// the hit texture coordinate becomes the Pointer, the interactor's select input (trigger) is the left button and its UI scroll input
    /// (thumbstick) scrolls the page. Uses the same Backend pointer calls as <see cref="MouseKeyboardPanelInput"/>.
    /// </summary>
    public sealed class ControllerRayPanelInput : MonoBehaviour
    {
        [SerializeField] BrowserPanel panel;
        [SerializeField] NearFarInteractor interactor;
        [Tooltip("Page pixels per second at full thumbstick deflection.")]
        [SerializeField] float scrollPixelsPerSecond = 1200f;
        [SerializeField] float scrollDeadzone = 0.2f;

        readonly ControllerRayPointer pointer = new ControllerRayPointer();
        MeshCollider panelCollider;

        void Awake()
        {
            if (interactor == null) interactor = GetComponent<NearFarInteractor>();
            if (panel != null) panelCollider = panel.GetComponent<MeshCollider>();
        }

        void Update()
        {
            if (panel == null || interactor == null || panelCollider == null) return;
            var backend = panel.Backend;
            if (backend == null || !backend.IsConnected) return;

            var origin = interactor.curveOrigin;
            bool hit = false;
            RaycastHit info = default;
            if (origin != null) hit = panelCollider.Raycast(new Ray(origin.position, origin.forward), out info, float.MaxValue);

            var step = pointer.Step(hit, info.textureCoord, interactor.selectInput.ReadIsPerformed());
            if (step.Move) backend.PointerMove(step.Uv);
            if (step.Down) backend.PointerDown(step.Uv, PointerButton.Left);
            if (step.Up) backend.PointerUp(step.Uv, PointerButton.Left);

            if (hit)
            {
                var delta = PanelInputMapping.ThumbstickScroll(interactor.uiScrollInput.ReadValue(), scrollDeadzone, scrollPixelsPerSecond, Time.deltaTime);
                if (delta != Vector2.zero) backend.Scroll(step.Uv, delta);
            }
        }
    }
}
