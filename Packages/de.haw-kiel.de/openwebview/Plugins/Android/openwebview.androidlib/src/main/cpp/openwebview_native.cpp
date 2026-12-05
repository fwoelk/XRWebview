// OpenWebView native render plugin (Tier B).
//
// B0 scaffold: this file exists to prove the NDK toolchain + Unity-Gradle externalNativeBuild +
// runtime load path all work end-to-end before any Vulkan / AHardwareBuffer code is written. It
// exports a single trivial probe the C# side calls; success means libopenwebview_native.so built,
// got packaged into the APK, loaded, and is callable.
//
// Later stages add: B1 IUnityGraphicsVulkan device access + CreateExternalTexture, B2/B3 import an
// AHardwareBuffer as a VkImage per frame, B4 fences/semaphores + capability fallback to Tier A.

#include <android/log.h>

#define OWV_LOG_TAG "OpenWebViewNative"
#define OWV_LOGI(...) __android_log_print(ANDROID_LOG_INFO, OWV_LOG_TAG, __VA_ARGS__)

extern "C" {

// Trivial round-trip: C# passes x and expects x+1 back. Also logs so the load is visible in logcat.
int owv_native_probe(int x) {
    OWV_LOGI("owv_native_probe(%d) — native plugin loaded", x);
    return x + 1;
}

} // extern "C"
