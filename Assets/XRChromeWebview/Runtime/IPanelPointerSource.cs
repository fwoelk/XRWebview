using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>
    /// A pointing device as the Panel's Toolbar sees it: where it points in the world, whether its primary button is held,
    /// and whether its Back button went down this frame. The Controller ray implements it and registers with the <see cref="BrowserPanel"/>.
    /// </summary>
    public interface IPanelPointerSource
    {
        /// <summary>World point the device points at (the ray's end, or the mouse ray on the Panel plane); false when it points at nothing.</summary>
        bool TryGetPoint(out Vector3 world);

        /// <summary>Trigger or left mouse button.</summary>
        bool Select { get; }

        bool BackPressedThisFrame { get; }
    }

    public static class PanelPointing
    {
        const float PlaneTolerance = 0.03f;

        /// <summary>The source's point in meters from the Panel center on the Panel plane (y up); false when it points at nothing near the Panel.</summary>
        public static bool TryLocal(IPanelPointerSource source, Transform panel, out Vector2 local)
        {
            local = default;
            if (!source.TryGetPoint(out var world)) return false;
            if (Mathf.Abs(new Plane(-panel.forward, panel.position).GetDistanceToPoint(world)) > PlaneTolerance) return false;
            var p = panel.InverseTransformPoint(world);
            local = new Vector2(p.x * panel.localScale.x, p.y * panel.localScale.y);
            return true;
        }
    }
}
