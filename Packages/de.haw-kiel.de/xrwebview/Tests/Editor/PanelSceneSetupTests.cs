using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.XR.Interaction.Toolkit.UI;
using XRWebview.Editor;

namespace XRWebview.Tests
{
    public class PanelSceneSetupTests
    {
        static Scene EmptyScene() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        static int Count<T>(Scene scene) where T : Component
        {
            var n = 0;
            foreach (var root in scene.GetRootGameObjects()) n += root.GetComponentsInChildren<T>(true).Length;
            return n;
        }

        [Test]
        public void Apply_OnEmptyScene_AddsTheThreeObjects()
        {
            var scene = EmptyScene();

            Assert.AreEqual(3, PanelSceneSetup.Apply(scene));

            Assert.AreEqual(1, Count<XRUIToolkitManager>(scene));
            Assert.AreEqual(1, Count<PanelInputConfiguration>(scene));
            Assert.AreEqual(1, Count<EventSystem>(scene));
            Assert.AreEqual(1, Count<XRUIInputModule>(scene));
        }

        [Test]
        public void Apply_Twice_AddsNothingTheSecondTime()
        {
            var scene = EmptyScene();
            PanelSceneSetup.Apply(scene);
            var objects = scene.rootCount;

            Assert.AreEqual(0, PanelSceneSetup.Apply(scene));

            Assert.AreEqual(objects, scene.rootCount);
            Assert.AreEqual(1, Count<XRUIToolkitManager>(scene));
            Assert.AreEqual(1, Count<PanelInputConfiguration>(scene));
            Assert.AreEqual(1, Count<EventSystem>(scene));
        }

        [Test]
        public void Apply_WithExistingEventSystem_KeepsIt()
        {
            var scene = EmptyScene();
            new GameObject("My EventSystem", typeof(EventSystem), typeof(XRUIInputModule));

            Assert.AreEqual(2, PanelSceneSetup.Apply(scene));

            Assert.AreEqual(1, Count<EventSystem>(scene));
        }
    }
}
