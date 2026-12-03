#if UNITY_EDITOR
using System;
using System.Collections;
using NUnit.Framework;
using OpenWebViewKit;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace XRWebview.Tests
{
    public sealed class RemoteBrowserSwitchPlayModeTests
    {
        const string PrefabPath = "Packages/de.haw-kiel.de.xrwebview/Panel/BrowserPanel.prefab";

        sealed class FakeHeadsetWebView : IHeadsetWebView
        {
            public Texture Texture { get; set; }
            public bool IsReady { get; set; } = true;

            public event Action<string> OnPageStarted;
            public event Action OnPageLoaded;
            public event Action<string> OnUrlChanged;
            public event Action<string> OnTitleChanged;
            public event Action<bool, bool> OnNavStateChanged;
            public event Action<string> OnError;
            public event Action<bool> OnInputFocusChanged;
            public event Action<WebHoverKind, string> OnHoverChanged;

            public void SetResolution(int width, int height, int dpi) { }
            public void LoadUrl(string url) { }
            public void Reload() { }
            public void Back() { }
            public void Forward() { }
            public void PointerDown(Vector2 uv) { }
            public void PointerMove(Vector2 uv) { }
            public void PointerUp(Vector2 uv) { }
            public void Hover(Vector2 uv) { }
            public void HoverExit(Vector2 uv) { }
            public void Scroll(Vector2 delta, Vector2 atUv) { }
            public void SendText(string text) { }
            public void SendKey(int androidKeyCode) { }
            public void ExecuteJavaScript(string js, Action<string> onResult) { }
            public void Dispose() { }
        }

        GameObject parent;
        GameObject instance;
        BrowserPanel panel;
        UIDocument ui;
        Texture2D headsetTexture;

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            BrowserPanel.HeadsetPlatformOverride = null;
            BrowserPanel.HeadsetWebViewFactory = null;
            if (parent != null) UnityEngine.Object.Destroy(parent);
            if (headsetTexture != null) UnityEngine.Object.Destroy(headsetTexture);
        }

        IEnumerator Boot(bool? headsetOverride, bool remoteBrowser)
        {
            LogAssert.ignoreFailingMessages = true; // unreachable remote endpoint on purpose
            BrowserPanel.HeadsetPlatformOverride = headsetOverride;
            headsetTexture = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            BrowserPanel.HeadsetWebViewFactory = _ => new FakeHeadsetWebView { Texture = headsetTexture, IsReady = true };

            parent = new GameObject("Parent");
            parent.SetActive(false);
            instance = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), parent.transform);
            panel = instance.GetComponent<BrowserPanel>();
            var so = new SerializedObject(panel);
            so.FindProperty("remoteBrowser").boolValue = remoteBrowser;
            so.FindProperty("useEditorChrome").boolValue = false;
            so.FindProperty("endpoint").stringValue = "http://127.0.0.1:1";
            so.ApplyModifiedPropertiesWithoutUndo();
            parent.SetActive(true);

            ui = instance.GetComponentInChildren<UIDocument>();
            for (int i = 0; i < 120 && !(ui.rootVisualElement != null && ui.rootVisualElement.Q(PageView.ElementName)?.contentRect.width > 0f); i++)
                yield return null;
            Assert.IsNotNull(ui.rootVisualElement);
            yield return null;
        }

        static DisplayStyle OverlayDisplay(UIDocument ui) => ui.rootVisualElement.Q("overlay").style.display.value;
        static string BackendLabelText(UIDocument ui) => ui.rootVisualElement.Q<Label>("backend").text;

        [UnityTest]
        public IEnumerator EditorPlayMode_DefaultRemoteBrowserFalse_UsesCdpBackend_AndShowsOverlay()
        {
            yield return Boot(headsetOverride: null, remoteBrowser: false);

            Assert.IsInstanceOf<CdpBackend>(panel.Backend);
            Assert.AreEqual(DisplayStyle.Flex, OverlayDisplay(ui));
            Assert.AreEqual("Remote Browser", BackendLabelText(ui));
        }

        [UnityTest]
        public IEnumerator HeadsetPlayMode_DefaultRemoteBrowserFalse_UsesHeadsetBackend_HidesOverlay_AndFlipsPageImage()
        {
            yield return Boot(headsetOverride: true, remoteBrowser: false);

            Assert.IsInstanceOf<OpenWebViewBackend>(panel.Backend);
            Assert.AreEqual(DisplayStyle.None, OverlayDisplay(ui));
            Assert.AreEqual("OpenWebView", BackendLabelText(ui));

            var pageImage = ui.rootVisualElement.Q(PageView.ImageElementName);
            Assert.AreSame(headsetTexture, pageImage.style.backgroundImage.value.texture);
            Assert.AreEqual(new Vector3(1f, -1f, 1f), pageImage.resolvedStyle.scale.value);
        }

        [UnityTest]
        public IEnumerator HeadsetPlayMode_TogglingRemoteBrowserAtRuntime_SwitchesBackend_OverlayVisibility_AndOrientation()
        {
            yield return Boot(headsetOverride: true, remoteBrowser: false);

            var pageImage = ui.rootVisualElement.Q(PageView.ImageElementName);
            Assert.IsInstanceOf<OpenWebViewBackend>(panel.Backend);
            Assert.AreEqual(DisplayStyle.None, OverlayDisplay(ui));
            Assert.AreEqual("OpenWebView", BackendLabelText(ui));
            Assert.AreEqual(new Vector3(1f, -1f, 1f), pageImage.resolvedStyle.scale.value);

            // Switch to Remote Browser via public property.
            panel.RemoteBrowser = true;
            yield return null;
            yield return null;

            Assert.IsInstanceOf<CdpBackend>(panel.Backend);
            Assert.AreEqual(DisplayStyle.Flex, OverlayDisplay(ui));
            Assert.AreEqual("Remote Browser", BackendLabelText(ui));
            Assert.AreEqual(new Vector3(1f, 1f, 1f), pageImage.resolvedStyle.scale.value);

            // Switch back to Headset Browser via Inspector (SerializedObject).
            var so = new SerializedObject(panel);
            so.FindProperty("remoteBrowser").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
            yield return null;
            yield return null;

            Assert.IsInstanceOf<OpenWebViewBackend>(panel.Backend);
            Assert.AreEqual(DisplayStyle.None, OverlayDisplay(ui));
            Assert.AreEqual("OpenWebView", BackendLabelText(ui));
            Assert.AreEqual(new Vector3(1f, -1f, 1f), pageImage.resolvedStyle.scale.value);
        }
    }
}
#endif
