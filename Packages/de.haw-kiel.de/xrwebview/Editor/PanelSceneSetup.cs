using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace XRWebview.Editor
{
    /// <summary>Adds the scene objects a <see cref="BrowserPanel"/> needs, when missing. An XRI rig is a prerequisite and not added.</summary>
    public static class PanelSceneSetup
    {
        [MenuItem("Tools/XR Webview/Set Up Scene")]
        static void SetUpActiveScene()
        {
            var scene = SceneManager.GetActiveScene();
            var added = Apply(scene);
            if (added > 0) EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"XR Webview: {added} object(s) added to scene '{scene.name}'.");
        }

        /// <summary>Returns the number of objects added; running it again returns 0.</summary>
        public static int Apply(Scene scene)
        {
            var added = 0;
            if (!Has<EventSystem>(scene))
            {
                Create<EventSystem>(scene, "EventSystem").gameObject.AddComponent<XRUIInputModule>();
                added++;
            }
            if (!Has<XRUIToolkitManager>(scene))
            {
                Create<XRUIToolkitManager>(scene, "XR UI Toolkit Manager");
                added++;
            }
            if (!Has<PanelInputConfiguration>(scene))
            {
                var config = Create<PanelInputConfiguration>(scene, "Panel Input Configuration");
                var so = new SerializedObject(config);
                so.FindProperty("m_Settings.m_ProcessWorldSpaceInput").boolValue = true;
                so.FindProperty("m_Settings.m_PanelInputRedirection").intValue = 1;
                so.ApplyModifiedPropertiesWithoutUndo();
                added++;
            }
            return added;
        }

        static bool Has<T>(Scene scene) where T : Component
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponentInChildren<T>(true) != null) return true;
            return false;
        }

        static T Create<T>(Scene scene, string name) where T : Component
        {
            var go = new GameObject(name);
            SceneManager.MoveGameObjectToScene(go, scene);
            return go.AddComponent<T>();
        }
    }
}
