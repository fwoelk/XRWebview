#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.InputSystem;
using XRWebview;

/// <summary>
/// Demo scene only: the left thumbstick sizes the Panel through the Host app API (<see cref="BrowserPanel.SetSize(Vector2)"/>),
/// x for the width and y for the height. Every call re-lays out the page, so the size is applied a few times a second, not every frame.
/// </summary>
public sealed class PanelSizeStickDemo : MonoBehaviour
{
    const float Deadzone = 0.2f;
    const float MetersPerSecond = 0.6f;
    const float ApplyInterval = 0.25f;

    static readonly Vector2 MinMeters = new Vector2(640f, 360f) / PanelGeometry.PixelsPerMeter;
    static readonly Vector2 MaxMeters = new Vector2(1920f, 1080f) / PanelGeometry.PixelsPerMeter;

    BrowserPanel panel;
    InputAction stick;
    Vector2 sizeMeters = new Vector2(1280f, 720f) / PanelGeometry.PixelsPerMeter;
    float lastApplied;
    bool dirty;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        var found = FindAnyObjectByType<BrowserPanel>();
        if (found == null) return;
        new GameObject(nameof(PanelSizeStickDemo)).AddComponent<PanelSizeStickDemo>().panel = found;
    }

    void OnEnable()
    {
        stick = new InputAction("PanelSize", InputActionType.Value, "<XRController>{LeftHand}/{Primary2DAxis}");
        stick.Enable();
    }

    void OnDisable()
    {
        stick.Disable();
        stick.Dispose();
    }

    void Update()
    {
        var value = stick.ReadValue<Vector2>();
        if (value.magnitude > Deadzone)
        {
            sizeMeters = Vector2.Min(Vector2.Max(sizeMeters + value * MetersPerSecond * Time.deltaTime, MinMeters), MaxMeters);
            dirty = true;
        }

        if (dirty && Time.unscaledTime - lastApplied >= ApplyInterval)
        {
            panel.SetSize(sizeMeters);
            lastApplied = Time.unscaledTime;
            dirty = false;
        }
    }
}
#endif
