using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Feedback;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace XRWebview
{
    /// <summary>
    /// The XRI interactable of the Panel's document (its <c>Colliders</c> are assigned in the prefab). It makes the document a target for the
    /// Controller ray and poke. On the page only our per-link haptic tick should fire (decision 15 in #30), so while an interactor starts
    /// hovering or selecting this interactable, that interactor's rig <see cref="SimpleHapticFeedback"/> hover and select impulses are
    /// switched off for the duration of the interactor's own enter events (which run between this component's "-ing" and "-ed" callbacks).
    /// The document also holds the Toolbar, whose hover haptic stays: the impulses are only switched off when the interactor points at the page view.
    /// </summary>
    public sealed class PageInteractable : XRSimpleInteractable
    {
        readonly List<SimpleHapticFeedback> muted = new List<SimpleHapticFeedback>();
        readonly List<(bool hover, bool select)> mutedFlags = new List<(bool, bool)>();

        protected override void OnHoverEntering(HoverEnterEventArgs args)
        {
            base.OnHoverEntering(args);
            Mute(args.interactorObject);
        }

        protected override void OnHoverEntered(HoverEnterEventArgs args)
        {
            Unmute();
            base.OnHoverEntered(args);
        }

        protected override void OnSelectEntering(SelectEnterEventArgs args)
        {
            base.OnSelectEntering(args);
            Mute(args.interactorObject);
        }

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            Unmute();
            base.OnSelectEntered(args);
        }

        bool PointsAtPage(IXRInteractor interactor)
        {
            var panel = GetComponentInParent<BrowserPanel>();
            if (panel == null) return false;
            return PanelInputMapping.IsOverPage(panel.transform.InverseTransformPoint(HitPoint(interactor)), panel.PageSize);
        }

        Vector3 HitPoint(IXRInteractor interactor)
        {
            if (interactor is XRRayInteractor ray && ray.TryGetCurrent3DRaycastHit(out var hit)) return hit.point;
            return interactor.GetAttachTransform(this).position;
        }

        readonly List<IXRInteractor> registered = new List<IXRInteractor>();

        /// <summary>
        /// Adds the controllers whose ray is on the page view now: their hand and where they hit. For choosing who feels a cue. XRI does not
        /// list the page as hovered while it handles the hit as UI, so the rays are intersected with the page directly.
        /// </summary>
        internal void GetPointing(List<PointingHand> into)
        {
            var panel = GetComponentInParent<BrowserPanel>();
            if (panel == null || interactionManager == null) return;
            registered.Clear();
            interactionManager.GetRegisteredInteractors(registered);
            foreach (var interactor in registered)
            {
                if (!(interactor is IXRRayProvider ray) || !(interactor is Behaviour behaviour) || !behaviour.isActiveAndEnabled) continue;
                var origin = ray.GetOrCreateRayOrigin();
                var panelTransform = panel.transform;
                if (!PanelInputMapping.TryHitPage(panelTransform.InverseTransformPoint(origin.position), panelTransform.InverseTransformDirection(origin.forward), panel.PageSize, out var hitLocal))
                    continue;
                HapticHand hand;
                switch (interactor.handedness)
                {
                    case InteractorHandedness.Left: hand = HapticHand.Left; break;
                    case InteractorHandedness.Right: hand = HapticHand.Right; break;
                    default: hand = HapticHand.None; break;
                }
                into.Add(new PointingHand(hand, panelTransform.TransformPoint(hitLocal)));
            }
        }

        void Mute(IXRInteractor interactor)
        {
            Unmute();
            if (!(interactor is Component component) || !PointsAtPage(interactor)) return;
            foreach (var feedback in component.transform.root.GetComponentsInChildren<SimpleHapticFeedback>(true))
            {
                if (feedback.GetInteractorSource() != interactor) continue;
                muted.Add(feedback);
                mutedFlags.Add((feedback.playHoverEntered, feedback.playSelectEntered));
                feedback.playHoverEntered = false;
                feedback.playSelectEntered = false;
            }
        }

        void Unmute()
        {
            for (int i = 0; i < muted.Count; i++)
            {
                if (muted[i] == null) continue;
                muted[i].playHoverEntered = mutedFlags[i].hover;
                muted[i].playSelectEntered = mutedFlags[i].select;
            }
            muted.Clear();
            mutedFlags.Clear();
        }
    }
}
