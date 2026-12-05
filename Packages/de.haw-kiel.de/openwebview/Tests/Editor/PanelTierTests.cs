using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace OpenWebViewKit.Tests
{
    /// <summary>
    /// The capture tier is a product decision — Tier B ships, Tier A is the fallback — and it lives in
    /// two places that silently disagreed: the field initializer and the prefab's serialized value.
    /// This keeps the prefab honest against <see cref="OpenWebView.DefaultUseGpuCompositing"/>.
    /// </summary>
    public class PanelTierTests
    {
        const string PrefabPath = "Packages/com.reidpersson.openwebview/Runtime/WebViewPanel.prefab";

        [Test]
        public void Prefab_SerializesTheDefaultCaptureTier()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, "the panel prefab should be reachable inside the embedded package");

            var web = prefab.GetComponent<OpenWebView>();
            Assert.IsNotNull(web, "the panel prefab should carry an OpenWebView");

            var tier = new SerializedObject(web).FindProperty("_useGpuCompositing");
            Assert.AreEqual(OpenWebView.DefaultUseGpuCompositing, tier.boolValue,
                "the prefab's capture tier drifted from DefaultUseGpuCompositing");
        }
    }
}
