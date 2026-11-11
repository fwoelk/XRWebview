using UnityEngine;

namespace XRChromeWebview
{
    /// <summary>Puts the Panel in front of the user's head once, shortly after start, because the rig's own forward is arbitrary on a headset.</summary>
    public sealed class PanelPlacement : MonoBehaviour
    {
        const float SettleSeconds = 1f;
        const float Distance = 1.5f;

        float enabledAt;
        bool placed;

        /// <summary>Panel pose at eye height, <paramref name="distance"/> meters along the head's yaw, facing the user. Pitch and roll are ignored.</summary>
        public static void InFrontOfHead(Vector3 headPosition, Quaternion headRotation, float distance, out Vector3 position, out Quaternion rotation)
        {
            Vector3 forward = headRotation * Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) // looking straight up or down: use the head's up as the yaw reference
            {
                forward = headRotation * Vector3.up;
                forward.y = 0f;
            }
            forward.Normalize();
            position = headPosition + forward * distance;
            rotation = Quaternion.LookRotation(forward);
        }

        void OnEnable()
        {
            enabledAt = Time.unscaledTime;
            placed = false;
        }

        void Update()
        {
            if (placed || Time.unscaledTime - enabledAt < SettleSeconds) return;
            Camera head = Camera.main;
            if (head == null) return;
            InFrontOfHead(head.transform.position, head.transform.rotation, Distance, out var position, out var rotation);
            transform.SetPositionAndRotation(position, rotation);
            placed = true;
            Debug.Log($"XRChromeWebview Panel placed at {position} in front of head at {head.transform.position}");
        }
    }
}
