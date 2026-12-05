using System.Collections.Generic;
using UnityEngine;

namespace XRWebview
{
    internal enum HapticHand { None, Left, Right }

    /// <summary>A controller pointing at the Panel: its hand and where its ray hits (world space).</summary>
    internal readonly struct PointingHand
    {
        public readonly HapticHand Hand;
        public readonly Vector3 Hit;

        public PointingHand(HapticHand hand, Vector3 hit)
        {
            Hand = hand;
            Hit = hit;
        }
    }

    /// <summary>Pure rule for which controller feels a cue. XRI does not say which Pointer belongs to which controller, so the nearest ray hit decides.</summary>
    internal static class HapticHandRule
    {
        /// <summary>The hand of the pointer with a hand whose ray hit is nearest <paramref name="cueWorld"/>; the right hand (as before) when there is none.</summary>
        public static HapticHand Choose(IReadOnlyList<PointingHand> pointing, Vector3 cueWorld)
        {
            var best = HapticHand.Right;
            float bestDistance = float.MaxValue;
            foreach (var p in pointing)
            {
                if (p.Hand == HapticHand.None) continue;
                float d = (p.Hit - cueWorld).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = p.Hand; }
            }
            return best;
        }
    }
}
