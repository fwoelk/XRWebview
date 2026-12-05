// Play Mode check of the UI Toolkit Panel in SampleScene, driven by a fake tracked right controller (InputTestFixture) instead of the XR
// Interaction Simulator, which needs OS focus. XRI, UI Toolkit, the Panel prefab and Chrome run for real; the checks read the test page's
// own counters over CDP. It boots once: XRI's rig does not survive the fixture resetting the Input System between tests.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using XRWebview.Cdp;

namespace XRWebview.Tests
{
    public sealed class PanelRayInputTests : InputTestFixture
    {
        const string ScenePath = "Assets/Scenes/SampleScene.unity";

        // Page coordinates are page pixels: the page view is the 1280x720 Viewport at the document's top left. Chrome renders it at 1.5 dpr, so the
        // page is 853x480 CSS pixels wide; zoom 1/1.5 lays the test page out in page pixels again.
        const string TestPage = @"<html><body style='zoom:0.666667;margin:0;font:24px sans-serif;height:6000px;background:linear-gradient(#fff,#88f)'>
<input id='f' style='position:absolute;left:100px;top:100px;width:300px;height:40px'>
<button id='b' style='position:absolute;left:500px;top:100px;width:200px;height:60px'>btn</button>
<a id='l' href='#x' style='position:absolute;left:100px;top:250px;font-size:40px'>a link</a>
<script>window.__clicks=0;window.__last='';window.__ev=[];
document.addEventListener('click',e=>{__clicks++;__last=e.target.id||e.target.tagName;});
['touchstart','touchend','touchcancel','mousedown'].forEach(t=>document.addEventListener(t,e=>__ev.push(t),{passive:true}));
</script></body></html>";

        static readonly Vector2 Button = new Vector2(600, 130), Field = new Vector2(250, 120), Link = new Vector2(150, 275), Centre = new Vector2(640, 360);
        static readonly Vector3 ControllerLocalPos = new Vector3(0.1f, -0.05f, 0.3f);

        Scene scene;
        BrowserPanel panel;
        PageView pageView;
        XRSimulatedController controller;
        Transform rightController, cameraOffset;
        CdpClient chrome;
        bool editableFocused;
        readonly List<string> failures = new List<string>();
        string step;
        JToken last;

        [UnityTest, Timeout(300000)]
        public IEnumerator Panel_TakesRayInputOnceAsTouch()
        {
            yield return Boot();
            yield return Step(Tap_OnButton_ClicksOnce());
            yield return Step(MouseClick_AlongsideTap_DoesNotClickAgain());
            yield return Step(Tap_OnField_FocusesIt());
            yield return Step(Hover_ReportsLink_AndLeavingClearsIt());
            yield return Step(Pointing_ReportsTheControllerWhoseRayIsOnThePage());
            yield return Step(Reticle_FollowsShowReticleAndTheStyle());
            yield return Step(Drag_ScrollsPage_WithMomentum_AndDoesNotClick());
            yield return Step(DraggingOffThePage_EndsTheTouchThere());
            yield return Step(Thumbstick_ScrollsPage());
            yield return Step(Toolbar_ReloadButton_ReloadsPage());
            yield return Step(Toolbar_AddressButton_OpensKeyboardForAddress());
            yield return Step(Panel_HasNoTextMeshChildrenOrScaleFixes());
            if (failures.Count > 0) Assert.Fail(string.Join("\n", failures));
        }

        // ---------- steps ----------

        IEnumerator Tap_OnButton_ClicksOnce()
        {
            yield return AimAt(Button);
            Check(panel.PointerOver, "the ray is on the page before the tap (the Pointer is not over the page: XRI does not deliver the ray)");
            yield return Tap();
            yield return Wait(0.5f);
            yield return Eval("JSON.stringify({c:__clicks,last:__last,ev:__ev})");
            var r = JObject.Parse((string)last);
            Check((int)r["c"] == 1 && (string)r["last"] == "b", "one Chrome click on the button, got " + r);
            Check(r["ev"].ToString().Contains("touchstart") && r["ev"].ToString().Contains("touchend"), "Chrome saw a touch, got " + r["ev"]);
        }

        IEnumerator MouseClick_AlongsideTap_DoesNotClickAgain()
        {
            var mouse = InputSystem.AddDevice<Mouse>();
            yield return AimAt(Button);
            var screen = Camera.main.WorldToScreenPoint(DocToWorld(Button));
            Set(mouse.position, (Vector2)screen);
            yield return Frames(3);
            Press(controller.triggerButton); Set(controller.trigger, 1f); Press(mouse.leftButton);
            yield return Frames(3);
            Release(controller.triggerButton); Set(controller.trigger, 0f); Release(mouse.leftButton);
            yield return Wait(0.5f);
            InputSystem.RemoveDevice(mouse);
            yield return Eval("__clicks");
            Check((int)last == 1, "exactly one Chrome click, got " + last);
        }

        IEnumerator Tap_OnField_FocusesIt()
        {
            yield return AimAt(Field);
            yield return Tap();
            yield return WaitFor(() => editableFocused, 2f);
            yield return Eval("document.activeElement.id");
            Check((string)last == "f", "the field has focus, got " + last);
            Check(editableFocused, "the page reports editable focus");
        }

        IEnumerator Hover_ReportsLink_AndLeavingClearsIt()
        {
            var changes = new List<HoverKind>();
            System.Action<HoverTarget> record = h => changes.Add(h.Kind);
            panel.HoverChanged += record;
            yield return AimAt(Link);
            yield return WaitFor(() => panel.Hover.Kind == HoverKind.Clickable, 2f);
            Check(panel.Hover.Kind == HoverKind.Clickable, "the link is the Hover target, got " + panel.Hover.Kind);
            Check(panel.PointerOver, "the Pointer is on the page");

            Aim(new Vector2(640, 1500)); // the ray leaves the page
            yield return WaitFor(() => panel.Hover.Kind == HoverKind.None, 2f);
            panel.HoverChanged -= record;
            Check(panel.Hover.Kind == HoverKind.None, "leaving the page clears the hover, got " + panel.Hover.Kind);
            Check(!panel.PointerOver, "the Pointer is off the page");
            // An earlier step may have left a Hover target behind, so the list can start with its reset to None.
            Check(changes.Count >= 2 && changes[changes.Count - 2] == HoverKind.Clickable && changes[changes.Count - 1] == HoverKind.None,
                  "HoverChanged reported Clickable, then None on leaving, got " + string.Join(", ", changes));
        }

        IEnumerator Pointing_ReportsTheControllerWhoseRayIsOnThePage()
        {
            var interactable = panel.GetComponentInChildren<PageInteractable>(true);
            var pointing = new List<PointingHand>();
            interactable.GetPointing(pointing);
            Check(pointing.Count == 0, "nobody points at the page while the ray is parked below it, got " + pointing.Count);

            yield return AimAt(Button);
            yield return Wait(0.3f);
            interactable.GetPointing(pointing);
            Check(pointing.Count == 1 && pointing[0].Hand == HapticHand.Right, "the right controller points at the page, got " + string.Join(",", pointing.Select(p => p.Hand)));
            Check(pointing.Count == 1 && Vector3.Distance(pointing[0].Hit, DocToWorld(Button)) < 0.03f, "its ray hit is on the button");
        }

        IEnumerator Reticle_FollowsShowReticleAndTheStyle()
        {
            var reticle = panel.transform.Find("PanelReticle");
            yield return WaitFor(() => reticle == null || !reticle.gameObject.activeSelf, 2f); // the ray is parked: the Reticle must be gone before it appears again
            // A slow transition: the colors are exact only because a Reticle that appears snaps to its target instead of easing from the old look.
            var style = new ReticleStyle { idleColor = Color.red, hoverColor = Color.red, outlineColor = Color.yellow, transitionSeconds = 5f }; // hover too: an earlier step may leave a Hover target behind
            panel.ReticleStyle = style;
            yield return AimAt(new Vector2(640, 600)); // plain page: the idle ring
            yield return Wait(0.2f);
            Check(reticle != null && reticle.gameObject.activeSelf, "the Reticle is drawn by default");
            Check(reticle != null && ShapeColors(reticle).Contains(Color.red), "the idle color of the style is on the ring, snapped");
            Check(reticle != null && ShapeColors(reticle).Contains(Color.yellow), "the outline color of the style is behind it");

            var cues = new List<HapticHand>();
            System.Action<FeedbackCues, HapticHand> played = (c, hand) => { if (c.Haptic != HapticCue.None) cues.Add(hand); };
            FeedbackOutput.Played += played;
            panel.ShowReticle = false;
            yield return Wait(0.2f);
            Check(!reticle.gameObject.activeSelf, "showReticle off hides the Reticle");
            yield return AimAt(Button); // hovering something clickable gives a haptic tick
            yield return Wait(0.3f);
            FeedbackOutput.Played -= played;
            Check(!reticle.gameObject.activeSelf, "the Reticle stays hidden over a button");
            Check(cues.Count >= 1, "the haptic cue still plays with showReticle off");
            Check(cues.Count >= 1 && cues[0] == HapticHand.Right, "the cue goes to the controller that points, the right one here, got " + (cues.Count > 0 ? cues[0].ToString() : "none"));
            yield return Eval("1"); // Chrome is still answering

            panel.ShowReticle = true;
            panel.ReticleStyle = new ReticleStyle();
            yield return Wait(0.2f);
            Check(reticle.gameObject.activeSelf, "showReticle on draws it again");
        }

        static List<Color> ShapeColors(Transform reticle) =>
            reticle.GetComponentsInChildren<MeshRenderer>(false).Select(r => r.sharedMaterial.color).ToList();

        IEnumerator Drag_ScrollsPage_WithMomentum_AndDoesNotClick()
        {
            yield return AimAt(new Vector2(640, 650));
            Press(controller.triggerButton); Set(controller.trigger, 1f);
            yield return null;
            float start = Time.unscaledTime;
            const float flick = 0.1f;
            while (Time.unscaledTime - start < flick)
            {
                Aim(Vector2.Lerp(new Vector2(640, 650), new Vector2(640, 250), (Time.unscaledTime - start) / flick));
                yield return null;
            }
            Aim(new Vector2(640, 250));
            yield return null;
            Release(controller.triggerButton); Set(controller.trigger, 0f);
            yield return null;
            var samples = new List<int>();
            for (int i = 0; i < 16; i++)
            {
                yield return Eval("Math.round(scrollY)");
                samples.Add((int)last);
                yield return Wait(0.1f);
            }
            yield return Eval("__clicks");
            Check(samples[samples.Count - 1] > 0, "the drag scrolled");
            Check(samples[samples.Count - 1] > samples[0] + 20, "the page keeps sliding after release: " + string.Join(", ", samples));
            Check((int)last == 0, "a drag is not a click, got " + last);
        }

        IEnumerator DraggingOffThePage_EndsTheTouchThere()
        {
            yield return AimAt(Centre);
            Press(controller.triggerButton); Set(controller.trigger, 1f);
            yield return Wait(0.3f); // time, not frames: headless frames take milliseconds, a Chrome round trip longer
            Aim(new Vector2(4000, 360)); // far right: the ray leaves the page with the trigger still held
            yield return Wait(0.5f);
            yield return Eval("JSON.stringify(__ev)");
            var whileHeld = (string)last;
            Release(controller.triggerButton); Set(controller.trigger, 0f);
            yield return Wait(0.5f);
            yield return Eval("JSON.stringify(__ev)");
            Check(whileHeld.Contains("touchend") || whileHeld.Contains("touchcancel"), "the touch ended in Chrome while the trigger was still held, got " + whileHeld);
            Check(((string)last).Split(new[] { "touchend", "touchcancel" }, System.StringSplitOptions.None).Length == 2, "the touch ended exactly once, got " + last);
        }

        IEnumerator Thumbstick_ScrollsPage()
        {
            yield return AimAt(Centre);
            Set(controller.primary2DAxis, new Vector2(0f, -1f)); // stick down: the page scrolls down
            yield return Wait(0.5f);
            Set(controller.primary2DAxis, Vector2.zero);
            yield return Wait(0.2f);
            yield return Eval("Math.round(scrollY)");
            Check((int)last > 50, "the thumbstick scrolled the page down, scrollY " + last);
        }

        IEnumerator Toolbar_ReloadButton_ReloadsPage()
        {
            yield return Eval("window.__marker = 1");
            yield return AimAt(ElementCenterOnPage("reload"));
            yield return Tap();
            yield return Wait(1.5f);
            yield return Eval("String(window.__marker)");
            Check((string)last == "undefined", "the Reload button reloaded the page, __marker " + last);
        }

        IEnumerator Toolbar_AddressButton_OpensKeyboardForAddress()
        {
            string clicked = null;
            System.Action<string> handler = a => clicked = a;
            PanelToolbar.AddressClicked += handler;
            yield return AimAt(ElementCenterOnPage("address"));
            yield return Tap();
            yield return Frames(5);
            PanelToolbar.AddressClicked -= handler;
            Check(clicked != null, "clicking the address raised AddressClicked");
        }

        IEnumerator Panel_HasNoTextMeshChildrenOrScaleFixes()
        {
            yield return null;
            Check(panel.GetComponentsInChildren<TextMesh>(true).Length == 0, "no TextMesh below the Panel");
            Check(panel.transform.localScale == Vector3.one, "the Panel is not stretched, scale " + panel.transform.localScale);
            Check(Mathf.Approximately(pageView.transform.localScale.x, pageView.transform.localScale.y), "the document scale is uniform");
        }

        // ---------- setup ----------

        UnityEngine.UIElements.VisualElement Chrome => pageView.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;

        // Centre of a document element in page pixels (origin at the page view's top left; the Toolbar lies above it, so y is negative).
        // In a world-space document, worldBound is in document units (100 pixels each) with y up, measured from the document centre.
        Vector2 ElementCenterOnPage(string name)
        {
            Vector2 d = (Chrome.Q(name).worldBound.center - Chrome.Q(PageView.ElementName).worldBound.center) * 100f;
            return new Vector2(640f + d.x, 360f - d.y);
        }

        IEnumerator Step(IEnumerator body)
        {
            step = body.GetType().Name.Split('>')[0].TrimStart('<');
            yield return LoadTestPage();
            Aim(new Vector2(640, 1500)); // park the ray below the page
            yield return Frames(5);
            yield return body;
        }

        void Check(bool ok, string what)
        {
            if (ok) return;
            failures.Add(step + ": " + what);
            Debug.Log("CHECK FAILED " + step + ": " + what);
        }

        IEnumerator Boot()
        {
            AllowRayInputWithoutEditorFocus();
            LogAssert.ignoreFailingMessages = true; // unrelated Editor errors (OpenXR without a runtime) must not fail a check
#if UNITY_EDITOR
            var op = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Additive));
            while (!op.isDone) yield return null;
#endif
            scene = SceneManager.GetSceneByPath(ScenePath);
            SceneManager.SetActiveScene(scene);
            var simulator = Object.FindAnyObjectByType<XRInteractionSimulator>();
            if (simulator != null) Object.Destroy(simulator.gameObject); // its devices go with it; ours replaces them
            yield return null;
            foreach (var d in InputSystem.devices.Where(d => d is XRSimulatedController || d is XRSimulatedHMD).ToList()) InputSystem.RemoveDevice(d);

            panel = Object.FindAnyObjectByType<BrowserPanel>();
            pageView = panel.GetComponentInChildren<PageView>();
            panel.EditableFocusChanged += focused => editableFocused = focused;
            rightController = Object.FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include).Select(i => i.transform.parent).First(t => t.name == "Right Controller");
            cameraOffset = rightController.parent;

            InputSystem.RegisterLayout<XRSimulatedController>();
            controller = InputSystem.AddDevice<XRSimulatedController>();
            InputSystem.SetDeviceUsage(controller, UnityEngine.InputSystem.CommonUsages.RightHand);
            yield return null;
            Press(controller.isTracked);
            Set(controller.trackingState, (int)(InputTrackingState.Position | InputTrackingState.Rotation));
            Aim(new Vector2(640, 1500));
            yield return WaitFor(() => rightController.gameObject.activeInHierarchy, 3f);
            Assert.IsTrue(rightController.gameObject.activeInHierarchy, "right controller active (modality " + XRInputModalityManager.currentInputMode.Value + ")");

            yield return WaitFor(() => panel.TryGetConnectedBackend(out var b) && b.Texture.width > 64, 30f);
            Assert.IsTrue(panel.TryGetConnectedBackend(out _), "connected to Chrome");
            yield return Await(ConnectChrome());
        }

        // UI Toolkit drops pointer input while the Editor application is not focused, as in a headless run, unless Unity thinks a remote device is
        // connected. XRI sets that only while an XR device is active, so without a headset the ray never reaches the Panel (#48).
        static void AllowRayInputWithoutEditorFocus()
        {
#if UNITY_EDITOR
            var system = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.DefaultEventSystem");
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var property = system?.GetProperty("IsEditorRemoteConnected", flags);
            var field = system?.GetField("IsEditorRemoteConnected", flags);
            Assert.IsTrue(property != null || field != null, "UI Toolkit's DefaultEventSystem.IsEditorRemoteConnected no longer exists: find the new way to take input while unfocused");
            System.Func<bool> always = () => true;
            if (property != null) property.SetValue(null, always); else field.SetValue(null, always);
#endif
        }

        IEnumerator LoadTestPage()
        {
            yield return Eval("window.__stale = 1"); // gone once the new page has replaced this one
            yield return Await(chrome.SendAsync("Page.navigate", new JObject { ["url"] = "data:text/html," + System.Uri.EscapeDataString(TestPage) }));
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 10f)
            {
                yield return Eval("location.protocol + document.readyState + !!document.getElementById('b') + (window.__stale === undefined)");
                if ((string)last == "data:completetruetrue") break;
                yield return Wait(0.1f);
            }
            Assert.AreEqual("data:completetruetrue", (string)last, "test page loaded");
            yield return Wait(0.5f); // a Frame of the test page
            editableFocused = false;
        }

        [UnityTearDown]
        public IEnumerator Unload()
        {
            chrome?.Dispose();
            chrome = null;
            if (scene.IsValid() && scene.isLoaded)
            {
                var op = SceneManager.UnloadSceneAsync(scene);
                while (op != null && !op.isDone) yield return null;
            }
        }

        async Task ConnectChrome()
        {
            using var http = new HttpClient();
            var targets = JArray.Parse(await http.GetStringAsync(BrowserPanel.EndpointProvider().TrimEnd('/') + "/json"));
            var page = targets.First(t => (string)t["type"] == "page");
            chrome = new CdpClient();
            await chrome.ConnectAsync(new System.Uri((string)page["webSocketDebuggerUrl"]));
        }

        // ---------- helpers ----------

        IEnumerator Eval(string expression)
        {
            var task = chrome.SendAsync("Runtime.evaluate", new JObject { ["expression"] = expression, ["returnByValue"] = true });
            yield return Await(task);
            last = task.Result["result"]?["value"];
        }

        IEnumerator Await(Task task)
        {
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) throw new System.Exception("in step " + step + " (Chrome connection or command failed): " + task.Exception.InnerException.Message, task.Exception.InnerException);
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) yield return null;
        }

        static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        static IEnumerator WaitFor(System.Func<bool> condition, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end) yield return null;
        }

        IEnumerator Tap()
        {
            Press(controller.triggerButton); Set(controller.trigger, 1f);
            yield return Frames(3);
            Release(controller.triggerButton); Set(controller.trigger, 0f);
            yield return null;
        }

        // The document is 1280x720 pixels at 100 per unit, centred on its transform.
        Vector3 DocToWorld(Vector2 px) => pageView.transform.TransformPoint((px.x - 640f) / 100f, (360f - px.y) / 100f, 0f);

        void Aim(Vector2 pagePx) => AimWorld(DocToWorld(pagePx));

        IEnumerator AimAt(Vector2 pagePx)
        {
            Aim(pagePx);
            yield return Frames(10);
        }

        // Places the controller at a fixed spot and turns it so its ray points at the world target.
        void AimWorld(Vector3 target)
        {
            var origin = cameraOffset.TransformPoint(ControllerLocalPos);
            Set(controller.devicePosition, ControllerLocalPos);
            Set(controller.deviceRotation, Quaternion.Inverse(cameraOffset.rotation) * Quaternion.LookRotation(target - origin));
        }
    }
}
