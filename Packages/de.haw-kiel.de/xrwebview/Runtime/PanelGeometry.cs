using UnityEngine;

namespace XRWebview
{
    /// <summary>The fixed density of the Viewport (ADR 0004) and what follows from it.</summary>
    public static class PanelGeometry
    {
        public const float PixelsPerMeter = 720f;

        /// <summary>Viewport pixels for a requested size in meters, rounded and clamped to <paramref name="min"/>..<paramref name="max"/> per axis.</summary>
        public static Vector2Int ViewportFor(Vector2 sizeMeters, Vector2Int min, Vector2Int max) => new Vector2Int(
            Mathf.Clamp(Mathf.RoundToInt(sizeMeters.x * PixelsPerMeter), min.x, max.x),
            Mathf.Clamp(Mathf.RoundToInt(sizeMeters.y * PixelsPerMeter), min.y, max.y));

        public static Vector2 SizeMeters(Vector2Int viewport) => new Vector2(viewport.x, viewport.y) / PixelsPerMeter;

        /// <summary>The Panel's transform sits at the center of the page: where it must go so the top-left corner stays put when the size changes.</summary>
        public static Vector3 AnchoredPosition(Vector3 position, Quaternion rotation, Vector2 oldSize, Vector2 newSize) =>
            position + rotation * new Vector3((newSize.x - oldSize.x) / 2f, -(newSize.y - oldSize.y) / 2f, 0f);
    }
}
