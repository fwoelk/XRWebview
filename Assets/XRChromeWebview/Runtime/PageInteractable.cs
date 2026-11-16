using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Feedback;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace XRChromeWebview
{
    /// <summary>
    /// The XRI interactable of the Panel's document (its <c>Colliders</c> are assigned in the prefab). It makes the document a target for the
    /// Controller ray and poke. On the page only our per-link haptic tick should fire (decision 15 in #30), so while an interactor starts
    /// hovering or selecting this interactable, that interactor's rig <see cref="SimpleHapticFeedback"/> hover and select impulses are
    /// switched off for the duration of the interactor's own enter events (which run between this component's "-ing" and "-ed" callbacks).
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

        void Mute(IXRInteractor interactor)
        {
            Unmute();
            if (!(interactor is Component component)) return;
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
