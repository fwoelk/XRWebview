#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace XRWebview.Tests
{
    public sealed class PageViewOrientationTests
    {
        const string PrefabPath = "Packages/de.haw-kiel.de.xrwebview/Panel/BrowserPanel.prefab";

        GameObject parent;
        GameObject instance;
        BrowserPanel panel;
        UIDocument ui;
        PageView pageViewComponent;
        Texture2D texture;

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            if (parent != null) Object.Destroy(parent);
            if (texture != null) Object.Destroy(texture);
        }

        IEnumerator Boot()
        {
            LogAssert.ignoreFailingMessages = true; // unreachable remote endpoint on purpose
            parent = new GameObject("Parent");
            parent.SetActive(false);
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), parent.transform);
            panel = instance.GetComponent<BrowserPanel>();
            var so = new SerializedObject(panel);
            so.FindProperty("useEditorChrome").boolValue = false;
            so.FindProperty("endpoint").stringValue = "http://127.0.0.1:1";
            so.ApplyModifiedPropertiesWithoutUndo();
            parent.SetActive(true);

            ui = instance.GetComponentInChildren<UIDocument>();
            pageViewComponent = ui.GetComponent<PageView>();
            for (int i = 0; i < 120 && !(ui.rootVisualElement != null && ui.rootVisualElement.Q(PageView.ElementName)?.contentRect.width > 0f); i++)
                yield return null;
            Assert.IsNotNull(ui.rootVisualElement);
            texture = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        }

        [UnityTest]
        public IEnumerator TopDownTexture_FlipsPageImageOnly_AndLeavesPageViewUnflipped()
        {
            yield return Boot();

            var pageView = ui.rootVisualElement.Q(PageView.ElementName);
            var pageImage = pageView.Q(PageView.ImageElementName);
            Assert.IsNotNull(pageImage);
            Assert.AreEqual(PickingMode.Ignore, pageImage.pickingMode);

            pageViewComponent.ApplyFrame(texture, topDown: true);
            yield return null;

            Assert.AreSame(texture, pageImage.style.backgroundImage.value.texture);
            Assert.IsNull(pageView.style.backgroundImage.value.texture, "texture must be drawn on page-image, not page-view");
            Assert.AreEqual(new Vector3(1f, -1f, 1f), pageImage.resolvedStyle.scale.value);
            Assert.AreEqual(new Vector3(1f, 1f, 1f), pageView.resolvedStyle.scale.value);
            Assert.AreEqual(pageView.contentRect.size, pageImage.contentRect.size);

            // Pointer coordinates on page-view remain unflipped: top of page-view (local y = 0) maps to UV y = 1.
            var topUv = PanelInputMapping.PageUv(new Vector3(pageView.contentRect.width * 0.5f, 0f, 0f), pageView.contentRect.size);
            var bottomUv = PanelInputMapping.PageUv(new Vector3(pageView.contentRect.width * 0.5f, pageView.contentRect.height, 0f), pageView.contentRect.size);
            Assert.AreEqual(1f, topUv.y, 1e-4f);
            Assert.AreEqual(0f, bottomUv.y, 1e-4f);

            // Switching to a bottom-up texture (CdpBackend) restores scale.y = +1.
            pageViewComponent.ApplyFrame(texture, topDown: false);
            yield return null;

            Assert.AreEqual(new Vector3(1f, 1f, 1f), pageImage.resolvedStyle.scale.value);
            Assert.AreEqual(new Vector3(1f, 1f, 1f), pageView.resolvedStyle.scale.value);
        }
    }
}
#endif
