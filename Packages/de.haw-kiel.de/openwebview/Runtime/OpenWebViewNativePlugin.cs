using UnityEngine;
using System.Runtime.CompilerServices;
#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
#endif

// The demo drives Tier B verification (e.g. the B1b solid-color external-texture test) through this
// otherwise-internal plugin binding.
[assembly: InternalsVisibleTo("OpenWebView.Demo")]

namespace OpenWebViewKit
{
    /// <summary>
    /// Thin binding to the native render plugin (<c>libopenwebview_native.so</c>) used by Tier B.
    ///
    /// Current state: B1a device probe + B1b solid-color external-texture path (proving native
    /// VkImage -> Unity texture). The AHardwareBuffer import (B2/B3) builds on this. Off-Android
    /// everything here is a no-op.
    /// </summary>
    internal static class OpenWebViewNativePlugin
    {
        /// <summary>Plugin event id for the one-time "create + clear the B1b test image" render callback.</summary>
        public const int RenderEventCreateTestImage = 1;

        /// <summary>Plugin event id to free resize-retired imported VkImages on the render thread
        /// (where it's safe — serialized with Unity's command building + vkDeviceWaitIdle). Pumped for
        /// a short window after SetResolution. No-op when nothing is retired.</summary>
        public const int RenderEventFreeRetired = 2;

#if UNITY_ANDROID && !UNITY_EDITOR
        const string Lib = "openwebview_native";

        [DllImport(Lib)] static extern int owv_native_probe(int x);
        [DllImport(Lib)] static extern int owv_native_renderer();
        [DllImport(Lib)] static extern int owv_native_vulkan_ready();
        [DllImport(Lib)] static extern int owv_native_probe_ahb_import();
        [DllImport(Lib)] static extern void owv_native_configure_event(int eventId);
        [DllImport(Lib)] static extern void owv_native_set_test_image(int w, int h, float r, float g, float b, float a);
        [DllImport(Lib)] static extern IntPtr owv_native_get_render_event_func();
        [DllImport(Lib)] static extern int owv_native_image_ready();
        [DllImport(Lib)] static extern IntPtr owv_native_get_image_ptr();
        [DllImport(Lib)] static extern IntPtr owv_native_get_current_image_ptr(long handle);

        /// <summary>True if the native .so loaded and is callable (probe round-trips x -> x+1).</summary>
        public static bool Probe()
        {
            try
            {
                int r = owv_native_probe(41);
                bool ok = r == 42;
                Debug.Log("[OpenWebView] native plugin probe: owv_native_probe(41) = " + r + (ok ? " (OK)" : " (UNEXPECTED)"));
                return ok;
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenWebView] native plugin failed to load/call (libopenwebview_native.so): " + e);
                return false;
            }
        }

        /// <summary>B1a: logs whether the plugin reached Unity's Vulkan device.</summary>
        public static void LogVulkanStatus()
        {
            try
            {
                int renderer = owv_native_renderer();
                bool ready = owv_native_vulkan_ready() == 1;
                Debug.Log("[OpenWebView] native Vulkan status: renderer=" + renderer +
                          " (21=Vulkan), deviceCaptured=" + ready);
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenWebView] native Vulkan status call failed: " + e);
            }
        }

        /// <summary>B3a: logs whether Unity's VkDevice can import AHardwareBuffers (decides whether
        /// B3 needs to enable the extension itself via InterceptInitialization).</summary>
        public static void LogAhbImportCapability()
        {
            try
            {
                int r = owv_native_probe_ahb_import();
                string verdict = r == 1 ? "AVAILABLE (extension enabled on Unity's device)"
                               : r == 0 ? "NOT enabled (will need InterceptInitialization)"
                               : "probe error " + r;
                Debug.Log("[OpenWebView] AHB import capability: " + verdict);
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenWebView] AHB import probe failed: " + e);
            }
        }

        /// <summary>True only if this device can run the Tier B GPU path (active renderer is Vulkan
        /// AND AHardwareBuffer import works). Used to fall back to Tier A on unsupported devices.</summary>
        public static bool CanUseGpuPath()
        {
            try
            {
                int renderer = owv_native_renderer();
                int ahb = owv_native_probe_ahb_import();
                bool ok = renderer == 21 && ahb == 1; // 21 = Vulkan
                Debug.Log("[OpenWebView] GPU-path capability: renderer=" + renderer + " ahbImport=" + ahb +
                          " -> " + (ok ? "Tier B (GPU)" : "Tier A fallback"));
                return ok;
            }
            catch (Exception e)
            {
                Debug.LogError("[OpenWebView] CanUseGpuPath failed: " + e);
                return false;
            }
        }

        // --- B1b: native solid-color external texture ---

        /// <summary>Configure the plugin event so Unity grants graphics-queue access during the callback.</summary>
        public static void ConfigureRenderEvent(int eventId)
        {
            try { owv_native_configure_event(eventId); }
            catch (Exception e) { Debug.LogError("[OpenWebView] ConfigureRenderEvent failed: " + e); }
        }

        /// <summary>Set the test image size + clear color (call before issuing the render event).</summary>
        public static void SetTestImage(int w, int h, Color c)
        {
            try { owv_native_set_test_image(w, h, c.r, c.g, c.b, c.a); }
            catch (Exception e) { Debug.LogError("[OpenWebView] SetTestImage failed: " + e); }
        }

        /// <summary>Issue the render-thread event that creates + clears the native image.</summary>
        public static void IssueRenderEvent(int eventId)
        {
            try { GL.IssuePluginEvent(owv_native_get_render_event_func(), eventId); }
            catch (Exception e) { Debug.LogError("[OpenWebView] IssueRenderEvent failed: " + e); }
        }

        /// <summary>True once the native image has been created and cleared.</summary>
        public static bool ImageReady()
        {
            try { return owv_native_image_ready() == 1; } catch { return false; }
        }

        /// <summary>Pointer to the VkImage handle for Texture2D.CreateExternalTexture (Zero until ready).</summary>
        public static IntPtr GetImagePtr()
        {
            try { return owv_native_get_image_ptr(); } catch { return IntPtr.Zero; }
        }

        /// <summary>VkImage* of the most recently imported WebView frame (AHB) for the given per-panel
        /// native handle, or Zero until its first import. Pass to CreateExternalTexture once, then
        /// UpdateExternalTexture each frame.</summary>
        public static IntPtr GetCurrentImagePtr(long handle)
        {
            try { return owv_native_get_current_image_ptr(handle); } catch { return IntPtr.Zero; }
        }
#else
        public static bool Probe() => false;
        public static void LogVulkanStatus() { }
        public static void LogAhbImportCapability() { }
        public static bool CanUseGpuPath() => false;
        public static void ConfigureRenderEvent(int eventId) { }
        public static void SetTestImage(int w, int h, Color c) { }
        public static void IssueRenderEvent(int eventId) { }
        public static bool ImageReady() => false;
        public static System.IntPtr GetImagePtr() => System.IntPtr.Zero;
        public static System.IntPtr GetCurrentImagePtr(long handle) => System.IntPtr.Zero;
#endif
    }
}
