// Play Mode check of the real Panel prefab with the Toolbar and Status Bar shown or hidden, and a Host app that owns the pose. The Remote Browser is
// unreachable on purpose: only the layout, the collider and the pose are looked at.
#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace XRWebview.Tests
{
    public sealed class PanelChromeLayoutTests
    {
        const string PrefabPath = "Packages/de.haw-kiel.de.xrwebview/Panel/BrowserPanel.prefab";
        const float Pixel = 1f / 1280f;

        GameObject parent;
        GameObject instance;
        BrowserPanel panel;
        UIDocument ui;
        BoxCollider box;

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            if (parent != null) Object.Destroy(parent);
        }

        // Instantiates the prefab under an inactive parent, applies the settings, then activates it so OnEnable and Awake see them.
        IEnumerator Boot(bool showToolbar, bool showStatusBar, bool hostOwnsPose)
        {
            LogAssert.ignoreFailingMessages = true; // "Cannot reach the Remote Browser"
            parent = new GameObject("Parent");
            parent.SetActive(false);
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), parent.transform);
            instance.transform.position = new Vector3(1f, 2f, 3f);
            panel = instance.GetComponent<BrowserPanel>();
            var so = new SerializedObject(panel);
            so.FindProperty("showToolbar").boolValue = showToolbar;
            so.FindProperty("showStatusBar").boolValue = showStatusBar;
            so.FindProperty("hostOwnsPose").boolValue = hostOwnsPose;
            so.FindProperty("useEditorChrome").boolValue = false;
            so.FindProperty("endpoint").stringValue = "http://127.0.0.1:1";
            so.ApplyModifiedPropertiesWithoutUndo();
            parent.SetActive(true);

            ui = instance.GetComponentInChildren<UIDocument>();
            box = ui.GetComponent<BoxCollider>();
            float expectedHeight = 720f + (showToolbar ? 56f : 0f) + (showStatusBar ? 56f : 0f);
            for (int i = 0; i < 120 && !(ui.rootVisualElement != null && ui.worldSpaceSize.y == expectedHeight); i++) yield return null;
            Assert.IsNotNull(ui.rootVisualElement, "the document has a root");
            Physics.SyncTransforms(); // Collider.bounds follows the transform only after a sync
        }

        static DisplayStyle DisplayOf(UIDocument ui, string name) => ui.rootVisualElement.Q(name).style.display.value;

        [UnityTest]
        public IEnumerator BothBarsHidden_PanelIsExactlyThePage()
        {
            yield return Boot(showToolbar: false, showStatusBar: false, hostOwnsPose: false);

            Assert.AreEqual(DisplayStyle.None, DisplayOf(ui, "toolbar"));
            Assert.AreEqual(DisplayStyle.None, DisplayOf(ui, "status-bar"));
            Assert.AreEqual(new Vector2(1280f, 720f), ui.worldSpaceSize);
            Assert.AreEqual(new Vector2(1280f, 720f) * Pixel, panel.PageSize);
            Assert.AreEqual(100f * Pixel, ui.transform.localScale.x, 1e-6f);
            Assert.AreEqual(100f * Pixel, ui.transform.localScale.y, 1e-6f);
            Assert.AreEqual(100f * Pixel, ui.transform.localScale.z, 1e-6f);
            var bounds = box.bounds;
            Assert.AreEqual(1280f * Pixel, bounds.size.x, 1e-4f);
            Assert.AreEqual(720f * Pixel, bounds.size.y, 1e-4f);
            Assert.AreEqual(instance.transform.position.y, bounds.center.y, 1e-4f);
        }

        [UnityTest]
        public IEnumerator BothBarsShown_IsTheDefaultAndStaysCentered()
        {
            yield return Boot(showToolbar: true, showStatusBar: true, hostOwnsPose: false);

            Assert.AreEqual(DisplayStyle.Flex, DisplayOf(ui, "toolbar"));
            Assert.AreEqual(DisplayStyle.Flex, DisplayOf(ui, "status-bar"));
            Assert.AreEqual(new Vector2(1280f, 832f), ui.worldSpaceSize);
            Assert.AreEqual(instance.transform.position.y, box.bounds.center.y, 1e-4f);
            Assert.IsNotNull(instance.GetComponent<PanelPlacement>(), "the default Panel places itself in front of the head");
        }

        [UnityTest]
        public IEnumerator ToolbarOnly_KeepsThePageAtTheOrigin_AndTheBoxCoversThePageAndTheToolbar()
        {
            yield return Boot(showToolbar: true, showStatusBar: false, hostOwnsPose: false);

            float origin = instance.transform.position.y;
            var bounds = box.bounds;
            Assert.AreEqual(origin - 360f * Pixel, bounds.min.y, 1e-4f, "the box ends at the page's bottom edge");
            Assert.AreEqual(origin + (360f + 56f) * Pixel, bounds.max.y, 1e-4f, "the box reaches over the Toolbar");
            Assert.AreEqual(DisplayStyle.None, DisplayOf(ui, "status-bar"));
        }

        [UnityTest]
        public IEnumerator StatusBarOnly_KeepsThePageAtTheOrigin_AndTheBoxCoversThePageAndTheStatusBar()
        {
            yield return Boot(showToolbar: false, showStatusBar: true, hostOwnsPose: false);

            float origin = instance.transform.position.y;
            var bounds = box.bounds;
            Assert.AreEqual(origin - (360f + 56f) * Pixel, bounds.min.y, 1e-4f, "the box reaches under the Status Bar");
            Assert.AreEqual(origin + 360f * Pixel, bounds.max.y, 1e-4f, "the box ends at the page's top edge");
        }

        [UnityTest]
        public IEnumerator HostOwnsPose_AddsNoPlacement_AndLeavesTheTransformAlone()
        {
            yield return Boot(showToolbar: true, showStatusBar: true, hostOwnsPose: true);
            var rotation = instance.transform.rotation;

            panel.SetSize(0.75f);
            yield return null;
            yield return null;

            Assert.IsNull(instance.GetComponent<PanelPlacement>());
            Assert.AreEqual(new Vector3(1f, 2f, 3f), instance.transform.position);
            Assert.AreEqual(rotation, instance.transform.rotation);
        }
    }
}
#endif
