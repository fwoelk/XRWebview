using UnityEngine;

namespace XRWebview
{
    /// <summary>The fixed density of the Viewport (ADR 0004) and what follows from it.</summary>
    public static class PanelGeometry
    {
        public const float PixelsPerMeter = 1280f;

        /// <summary>Viewport pixels for a requested size in meters, rounded and clamped to <paramref name="min"/>..<paramref name="max"/> per axis.</summary>
        public static Vector2Int ViewportFor(Vector2 sizeMeters, Vector2Int min, Vector2Int max) => new Vector2Int(
            Mathf.Clamp(Mathf.RoundToInt(sizeMeters.x * PixelsPerMeter), min.x, max.x),
            Mathf.Clamp(Mathf.RoundToInt(sizeMeters.y * PixelsPerMeter), min.y, max.y));

        public static Vector2 SizeMeters(Vector2Int viewport) => new Vector2(viewport.x, viewport.y) / PixelsPerMeter;

        /// <summary>
        /// Vertical offset in meters of the UI document from the Panel's origin so the page stays centered there, whichever bars the document has
        /// (heights in document pixels). The document is the page plus the bars, centered on its own origin; a one-sided bar puts its center off the page's, so the document moves toward the bar to bring the page back to the origin.
        /// </summary>
        public static float DocumentOffsetMeters(float topBarPixels, float bottomBarPixels) => (topBarPixels - bottomBarPixels) / 2f / PixelsPerMeter;

        /// <summary>The Panel's transform sits at the center of the page: where it must go so the top-left corner stays put when the size changes.</summary>
        public static Vector3 AnchoredPosition(Vector3 position, Quaternion rotation, Vector2 oldSize, Vector2 newSize) =>
            position + rotation * new Vector3((newSize.x - oldSize.x) / 2f, -(newSize.y - oldSize.y) / 2f, 0f);
    }
}
