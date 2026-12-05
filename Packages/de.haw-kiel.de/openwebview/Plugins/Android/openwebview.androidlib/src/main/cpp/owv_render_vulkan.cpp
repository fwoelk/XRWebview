// OpenWebView Tier B render plugin — Vulkan side.
//
// B1a: obtain Unity's VkDevice / graphics queue via IUnityGraphicsVulkan (done, verified).
// B1b (this stage): create an OPTIMAL VkImage on Unity's device, clear it to a solid color via a
// command buffer submitted on a render-thread plugin event (configured for queue access so we don't
// race Unity's queue), and expose a UnityVulkanImage* for Texture2D.CreateExternalTexture. Proves
// the native-VkImage -> Unity-texture path before any WebView/AHardwareBuffer (B2/B3).

// Enable Vulkan's Android platform bits (VkAndroidHardwareBufferPropertiesANDROID + the AHB import
// entry points). Must be defined BEFORE <vulkan/vulkan.h>, which IUnityGraphicsVulkan.h includes.
#define VK_USE_PLATFORM_ANDROID_KHR 1

#include <jni.h>
#include <android/log.h>
#include <android/hardware_buffer.h>
#include <android/hardware_buffer_jni.h>
#include <cstdint>
#include <pthread.h>

#include "Unity/IUnityInterface.h"
#include "Unity/IUnityGraphics.h"
#include "Unity/IUnityGraphicsVulkan.h"

#define OWV_TAG "OpenWebViewNative"
#define OWV_LOGI(...) __android_log_print(ANDROID_LOG_INFO, OWV_TAG, __VA_ARGS__)
#define OWV_LOGE(...) __android_log_print(ANDROID_LOG_ERROR, OWV_TAG, __VA_ARGS__)

namespace {

IUnityInterfaces*      s_Unity    = nullptr;
IUnityGraphics*        s_Graphics = nullptr;
IUnityGraphicsVulkan*  s_Vulkan   = nullptr;
UnityVulkanInstance    s_Inst     = {};
bool                   s_HaveDevice = false;

// B1b test image state. NOTE: Texture2D.CreateExternalTexture's Vulkan contract is a VkImage*
// (a POINTER to the VkImage handle), so s_image is a stable global and we hand C# &s_image — NOT
// a UnityVulkanImage* (that struct is for the AccessTexture-family APIs, used later in B3).
VkImage          s_image      = VK_NULL_HANDLE;
VkDeviceMemory   s_memory     = VK_NULL_HANDLE;
bool             s_imageReady = false;
int              s_imgW = 0, s_imgH = 0;
float            s_clear[4] = { 1.f, 0.f, 1.f, 1.f }; // default magenta

// Capture Unity's Vulkan instance/device. Safe to call repeatedly (idempotent).
void CaptureVulkan() {
    if (s_Unity == nullptr) return;
    if (s_Vulkan == nullptr) s_Vulkan = s_Unity->Get<IUnityGraphicsVulkan>();
    if (s_Vulkan == nullptr) {
        OWV_LOGE("IUnityGraphicsVulkan unavailable — is the active renderer Vulkan?");
        return;
    }
    s_Inst = s_Vulkan->Instance();
    s_HaveDevice = (s_Inst.device != VK_NULL_HANDLE);
    OWV_LOGI("CaptureVulkan: instance=%p physicalDevice=%p device=%p graphicsQueue=%p queueFamily=%u haveDevice=%d",
             (void*)s_Inst.instance, (void*)s_Inst.physicalDevice, (void*)s_Inst.device,
             (void*)s_Inst.graphicsQueue, s_Inst.queueFamilyIndex, s_HaveDevice ? 1 : 0);
}

uint32_t FindMemoryType(uint32_t typeBits, VkMemoryPropertyFlags props) {
    VkPhysicalDeviceMemoryProperties mp;
    vkGetPhysicalDeviceMemoryProperties(s_Inst.physicalDevice, &mp);
    for (uint32_t i = 0; i < mp.memoryTypeCount; ++i)
        if ((typeBits & (1u << i)) && (mp.memoryTypes[i].propertyFlags & props) == props)
            return i;
    return UINT32_MAX;
}

// Creates the image (OPTIMAL, SAMPLED|TRANSFER_DST), clears it to s_clear, and transitions it to
// SHADER_READ_ONLY_OPTIMAL. Runs on the render thread inside a queue-access event. One-time.
bool CreateAndClearImage() {
    if (s_imageReady) return true;
    if (!s_HaveDevice || s_imgW <= 0 || s_imgH <= 0) { OWV_LOGE("CreateAndClearImage: not ready (w=%d h=%d dev=%d)", s_imgW, s_imgH, s_HaveDevice); return false; }
    VkDevice dev = s_Inst.device;

    VkImageCreateInfo ici = { VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO };
    ici.imageType = VK_IMAGE_TYPE_2D;
    ici.format = VK_FORMAT_R8G8B8A8_UNORM;
    ici.extent = { (uint32_t)s_imgW, (uint32_t)s_imgH, 1 };
    ici.mipLevels = 1;
    ici.arrayLayers = 1;
    ici.samples = VK_SAMPLE_COUNT_1_BIT;
    ici.tiling = VK_IMAGE_TILING_OPTIMAL;
    ici.usage = VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT;
    ici.sharingMode = VK_SHARING_MODE_EXCLUSIVE;
    ici.initialLayout = VK_IMAGE_LAYOUT_UNDEFINED;
    if (vkCreateImage(dev, &ici, nullptr, &s_image) != VK_SUCCESS) { OWV_LOGE("vkCreateImage failed"); return false; }

    VkMemoryRequirements mr;
    vkGetImageMemoryRequirements(dev, s_image, &mr);
    VkMemoryAllocateInfo mai = { VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO };
    mai.allocationSize = mr.size;
    mai.memoryTypeIndex = FindMemoryType(mr.memoryTypeBits, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
    if (mai.memoryTypeIndex == UINT32_MAX) { OWV_LOGE("no device-local memory type"); return false; }
    if (vkAllocateMemory(dev, &mai, nullptr, &s_memory) != VK_SUCCESS) { OWV_LOGE("vkAllocateMemory failed"); return false; }
    vkBindImageMemory(dev, s_image, s_memory, 0);

    VkCommandPool pool = VK_NULL_HANDLE;
    VkCommandPoolCreateInfo pci = { VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO };
    pci.queueFamilyIndex = s_Inst.queueFamilyIndex;
    pci.flags = VK_COMMAND_POOL_CREATE_TRANSIENT_BIT;
    vkCreateCommandPool(dev, &pci, nullptr, &pool);

    VkCommandBuffer cb = VK_NULL_HANDLE;
    VkCommandBufferAllocateInfo cbai = { VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO };
    cbai.commandPool = pool;
    cbai.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
    cbai.commandBufferCount = 1;
    vkAllocateCommandBuffers(dev, &cbai, &cb);

    VkCommandBufferBeginInfo bi = { VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO };
    bi.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
    vkBeginCommandBuffer(cb, &bi);

    VkImageSubresourceRange range = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 };

    VkImageMemoryBarrier toDst = { VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER };
    toDst.oldLayout = VK_IMAGE_LAYOUT_UNDEFINED;
    toDst.newLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
    toDst.srcQueueFamilyIndex = toDst.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
    toDst.image = s_image;
    toDst.subresourceRange = range;
    toDst.srcAccessMask = 0;
    toDst.dstAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT;
    vkCmdPipelineBarrier(cb, VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 0, nullptr, 0, nullptr, 1, &toDst);

    VkClearColorValue col;
    col.float32[0] = s_clear[0]; col.float32[1] = s_clear[1]; col.float32[2] = s_clear[2]; col.float32[3] = s_clear[3];
    vkCmdClearColorImage(cb, s_image, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, &col, 1, &range);

    VkImageMemoryBarrier toRead = { VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER };
    toRead.oldLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
    toRead.newLayout = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;
    toRead.srcQueueFamilyIndex = toRead.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
    toRead.image = s_image;
    toRead.subresourceRange = range;
    toRead.srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT;
    toRead.dstAccessMask = VK_ACCESS_SHADER_READ_BIT;
    vkCmdPipelineBarrier(cb, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT, 0, 0, nullptr, 0, nullptr, 1, &toRead);

    vkEndCommandBuffer(cb);

    VkSubmitInfo si = { VK_STRUCTURE_TYPE_SUBMIT_INFO };
    si.commandBufferCount = 1;
    si.pCommandBuffers = &cb;
    if (vkQueueSubmit(s_Inst.graphicsQueue, 1, &si, VK_NULL_HANDLE) != VK_SUCCESS) { OWV_LOGE("vkQueueSubmit failed"); return false; }
    vkQueueWaitIdle(s_Inst.graphicsQueue);
    vkDestroyCommandPool(dev, pool, nullptr);

    s_imageReady = true;
    OWV_LOGI("CreateAndClearImage: image=%p %dx%d cleared rgba=(%.2f,%.2f,%.2f,%.2f) -> ready",
             (void*)s_image, s_imgW, s_imgH, s_clear[0], s_clear[1], s_clear[2], s_clear[3]);
    return true;
}

void UNITY_INTERFACE_API OnGfxDeviceEvent(UnityGfxDeviceEventType eventType) {
    if (eventType == kUnityGfxDeviceEventInitialize) {
        OWV_LOGI("gfx event: Initialize");
        CaptureVulkan();
    } else if (eventType == kUnityGfxDeviceEventShutdown) {
        OWV_LOGI("gfx event: Shutdown");
        s_HaveDevice = false;
        s_Vulkan = nullptr;
    }
}

// Plugin event ids (must match OpenWebViewNativePlugin.cs).
const int OWV_EVENT_CREATE_TEST_IMAGE = 1; // B1b solid-color test image
const int OWV_EVENT_FREE_RETIRED      = 2; // free resize-retired imports (render-thread-safe)
void FreeRetiredImports(); // defined below

// Render-thread callback issued via GL.IssuePluginEvent. Configured for queue access (see
// owv_native_configure_event) so we may submit to Unity's graphics queue here.
void UNITY_INTERFACE_API OnRenderEvent(int eventId) {
    if (eventId == OWV_EVENT_FREE_RETIRED) FreeRetiredImports();
    else CreateAndClearImage();
}

// ---- B3b: import AHardwareBuffers as VkImages ----

PFN_vkGetAndroidHardwareBufferPropertiesANDROID s_pfnGetAhbProps = nullptr;

// C# hands Unity &s_imports[idx].image — a pointer INTO this array — and Unity re-reads *ptr each
// frame (and for a few frames after the external texture is destroyed, due to deferred GPU deletion).
// So a slot's memory must NOT be zeroed or reused while Unity might still read it, or Unity reads
// VK_NULL_HANDLE / a wrong image and crashes in vkUpdateDescriptorSetWithTemplate (null deref).
//
// Each slot therefore has a lifecycle:
//   EMPTY  -> free to allocate
//   ACTIVE -> current capture generation; cached by AHB pointer (ImageReader recycles ~3 buffers)
//   RETIRED-> resized away; image + address kept STABLE and VALID while it ages down, so Unity's
//             not-yet-destroyed external texture keeps reading a live handle. After OWV_RETIRE_DELAY
//             render-thread frames the image is freed and the slot returns to EMPTY (reusable).
// New imports always take a FRESH empty slot, never a retired one — that's what fixes the resize
// crash (the old design reset the index and reused slots 0/1 immediately).
enum SlotState { SLOT_EMPTY = 0, SLOT_ACTIVE, SLOT_RETIRED };
struct ImportedAhb { AHardwareBuffer* ahb; VkImage image; VkDeviceMemory memory; int state; int age; };
const int OWV_MAX_IMPORTS = 48;       // current gen (~3) + several aging gens under rapid resize
const int OWV_RETIRE_DELAY = 12;      // frames a retired image stays alive before being freed

// Per-panel import state. C# threads a handle (this struct's address) through Java so each Tier B
// panel keeps its OWN slot ring + current index — a single global cache cross-contaminates two
// panels (both would display whichever imported last). The Vulkan device (s_Inst) stays global.
struct OwvInstance {
    ImportedAhb imports[OWV_MAX_IMPORTS];
    int currentIndex; // slot of the current frame's image, or -1
    bool inUse;
};
const int OWV_MAX_INSTANCES = 8;      // max simultaneous Tier B panels
OwvInstance s_instances[OWV_MAX_INSTANCES];
// Serializes all import-cache mutations across threads: ImportAhb / RetireActiveImports /
// ReleaseAllImports (Java UI thread) and FreeRetiredImports (Unity render thread). Without it, a
// living panel's render-thread drain could double-free a destroying panel's images. (pthread, not
// std::mutex, to keep the .so free of the C++ runtime/unwinder; the plugin builds -fno-exceptions.)
pthread_mutex_t s_cacheMutex = PTHREAD_MUTEX_INITIALIZER;
struct CacheLock { CacheLock() { pthread_mutex_lock(&s_cacheMutex); } ~CacheLock() { pthread_mutex_unlock(&s_cacheMutex); } };

OwvInstance* AllocInstance() {
    CacheLock lk;
    for (int i = 0; i < OWV_MAX_INSTANCES; ++i) {
        if (!s_instances[i].inUse) {
            s_instances[i] = OwvInstance{};
            s_instances[i].inUse = true;
            s_instances[i].currentIndex = -1;
            return &s_instances[i];
        }
    }
    OWV_LOGE("AllocInstance: no free instance (max %d Tier B panels)", OWV_MAX_INSTANCES);
    return nullptr;
}

bool LoadAhbImportFn() {
    if (s_pfnGetAhbProps) return true;
    if (!s_HaveDevice || s_Inst.getInstanceProcAddr == nullptr) return false;
    PFN_vkGetDeviceProcAddr gdpa = (PFN_vkGetDeviceProcAddr) s_Inst.getInstanceProcAddr(s_Inst.instance, "vkGetDeviceProcAddr");
    if (gdpa == nullptr) return false;
    s_pfnGetAhbProps = (PFN_vkGetAndroidHardwareBufferPropertiesANDROID)
        gdpa(s_Inst.device, "vkGetAndroidHardwareBufferPropertiesANDROID");
    return s_pfnGetAhbProps != nullptr;
}

uint32_t PickMemoryType(uint32_t bits) {
    for (uint32_t i = 0; i < 32; ++i) if (bits & (1u << i)) return i;
    return 0;
}

// Import an AHB into a VkImage (cached per AHB pointer; ImageReader recycles ~3 buffers) and set it
// as the current image. Returns true on success. Runs on the Java UI thread (caller: JNI).
bool ImportAhb(OwvInstance* inst, AHardwareBuffer* a) {
    if (!s_HaveDevice || a == nullptr || inst == nullptr) return false;
    CacheLock lk;
    // Cache hit within the current generation (ImageReader recycles a few buffers).
    for (int i = 0; i < OWV_MAX_IMPORTS; ++i) {
        if (inst->imports[i].state == SLOT_ACTIVE && inst->imports[i].ahb == a) { inst->currentIndex = i; return true; }
    }
    // Allocate a fresh EMPTY slot — never reuse an ACTIVE or still-aging RETIRED slot.
    int idx = -1;
    for (int i = 0; i < OWV_MAX_IMPORTS; ++i) if (inst->imports[i].state == SLOT_EMPTY) { idx = i; break; }
    if (idx < 0) { OWV_LOGE("ImportAhb: no free slot (all %d active/retired) — resizing faster than the retire drain?", OWV_MAX_IMPORTS); return false; }
    if (!LoadAhbImportFn()) { OWV_LOGE("ImportAhb: vkGetAndroidHardwareBufferPropertiesANDROID unavailable"); return false; }

    VkDevice dev = s_Inst.device;
    AHardwareBuffer_Desc d = {};
    AHardwareBuffer_describe(a, &d);

    VkAndroidHardwareBufferFormatPropertiesANDROID fmtProps = {};
    fmtProps.sType = VK_STRUCTURE_TYPE_ANDROID_HARDWARE_BUFFER_FORMAT_PROPERTIES_ANDROID;
    VkAndroidHardwareBufferPropertiesANDROID props = {};
    props.sType = VK_STRUCTURE_TYPE_ANDROID_HARDWARE_BUFFER_PROPERTIES_ANDROID;
    props.pNext = &fmtProps;
    if (s_pfnGetAhbProps(dev, a, &props) != VK_SUCCESS) { OWV_LOGE("ImportAhb: getAhbProps failed"); return false; }

    VkExternalMemoryImageCreateInfo extMem = {};
    extMem.sType = VK_STRUCTURE_TYPE_EXTERNAL_MEMORY_IMAGE_CREATE_INFO;
    extMem.handleTypes = VK_EXTERNAL_MEMORY_HANDLE_TYPE_ANDROID_HARDWARE_BUFFER_BIT_ANDROID;

    VkImageCreateInfo ici = {};
    ici.sType = VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO;
    ici.pNext = &extMem;
    ici.imageType = VK_IMAGE_TYPE_2D;
    ici.format = fmtProps.format; // RGBA8 AHB -> a known VkFormat (no external/ycbcr path needed)
    ici.extent = { d.width, d.height, 1 };
    ici.mipLevels = 1;
    ici.arrayLayers = 1;
    ici.samples = VK_SAMPLE_COUNT_1_BIT;
    ici.tiling = VK_IMAGE_TILING_OPTIMAL;
    ici.usage = VK_IMAGE_USAGE_SAMPLED_BIT;
    ici.sharingMode = VK_SHARING_MODE_EXCLUSIVE;
    ici.initialLayout = VK_IMAGE_LAYOUT_UNDEFINED;
    VkImage image = VK_NULL_HANDLE;
    if (vkCreateImage(dev, &ici, nullptr, &image) != VK_SUCCESS) { OWV_LOGE("ImportAhb: vkCreateImage failed (format=%d)", fmtProps.format); return false; }

    VkImportAndroidHardwareBufferInfoANDROID importInfo = {};
    importInfo.sType = VK_STRUCTURE_TYPE_IMPORT_ANDROID_HARDWARE_BUFFER_INFO_ANDROID;
    importInfo.buffer = a;
    VkMemoryDedicatedAllocateInfo dedicated = {};
    dedicated.sType = VK_STRUCTURE_TYPE_MEMORY_DEDICATED_ALLOCATE_INFO;
    dedicated.image = image;
    dedicated.pNext = &importInfo;
    VkMemoryAllocateInfo mai = {};
    mai.sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO;
    mai.pNext = &dedicated;
    mai.allocationSize = props.allocationSize;
    mai.memoryTypeIndex = PickMemoryType(props.memoryTypeBits);
    VkDeviceMemory mem = VK_NULL_HANDLE;
    if (vkAllocateMemory(dev, &mai, nullptr, &mem) != VK_SUCCESS) { OWV_LOGE("ImportAhb: vkAllocateMemory failed"); vkDestroyImage(dev, image, nullptr); return false; }
    if (vkBindImageMemory(dev, image, mem, 0) != VK_SUCCESS) { OWV_LOGE("ImportAhb: vkBindImageMemory failed"); vkFreeMemory(dev, mem, nullptr); vkDestroyImage(dev, image, nullptr); return false; }

    AHardwareBuffer_acquire(a); // hold a ref so the buffer outlives the Java Image (closed right away)
    inst->imports[idx].ahb = a;
    inst->imports[idx].image = image;
    inst->imports[idx].memory = mem;
    inst->imports[idx].state = SLOT_ACTIVE;
    inst->imports[idx].age = 0;
    inst->currentIndex = idx;
    OWV_LOGI("ImportAhb: imported AHB %ux%u vkformat=%d -> inst %p slot %d VkImage=%p", d.width, d.height, fmtProps.format, (void*)inst, idx, (void*)image);
    return true;
}

static void FreeImported(VkDevice dev, ImportedAhb& e) {
    if (e.image != VK_NULL_HANDLE) vkDestroyImage(dev, e.image, nullptr);
    if (e.memory != VK_NULL_HANDLE) vkFreeMemory(dev, e.memory, nullptr);
    if (e.ahb != nullptr) AHardwareBuffer_release(e.ahb);
    e = ImportedAhb{};
}

// UI thread (caller: setSize on resize). Mark every ACTIVE slot RETIRED and stamp its age, WITHOUT
// any Vulkan calls or touching the handle/memory: the image stays alive and its slot address stable,
// so Unity's not-yet-destroyed external texture keeps reading a valid VkImage. The render thread
// frees it once the age elapses (FreeRetiredImports). New imports take fresh EMPTY slots, so they
// never alias the address Unity is still reading — this is the actual resize-crash fix.
void RetireActiveImports(OwvInstance* inst) {
    if (inst == nullptr) return;
    CacheLock lk;
    for (int i = 0; i < OWV_MAX_IMPORTS; ++i) {
        if (inst->imports[i].state == SLOT_ACTIVE) { inst->imports[i].state = SLOT_RETIRED; inst->imports[i].age = OWV_RETIRE_DELAY; }
    }
    inst->currentIndex = -1;
}

// Render thread (plugin event OWV_EVENT_FREE_RETIRED, pumped once per frame by C# after a resize).
// Age each RETIRED slot one frame; free the ones that reach 0 (-> EMPTY, reusable). The delay keeps
// the image valid long enough for Unity to finish destroying the old external texture (and stop
// dereferencing the slot pointer). vkDeviceWaitIdle (only when actually freeing) makes the GPU finish
// first. No-op and cheap when nothing is retired.
void FreeRetiredImports() {
    if (!s_HaveDevice) return;
    CacheLock lk;
    VkDevice dev = s_Inst.device;
    int freed = 0, aging = 0;
    bool waited = false;
    // Global drain: age + free RETIRED slots across ALL instances (the render event carries no handle).
    for (int n = 0; n < OWV_MAX_INSTANCES; ++n) {
        if (!s_instances[n].inUse) continue;
        for (int i = 0; i < OWV_MAX_IMPORTS; ++i) {
            ImportedAhb& e = s_instances[n].imports[i];
            if (e.state != SLOT_RETIRED) continue;
            if (--e.age <= 0) {
                if (!waited) { vkDeviceWaitIdle(dev); waited = true; }
                FreeImported(dev, e); // -> ImportedAhb{} -> SLOT_EMPTY
                freed++;
            } else {
                aging++;
            }
        }
    }
    if (freed) OWV_LOGI("FreeRetiredImports: freed %d retired image(s), %d still aging", freed, aging);
}

// Free every imported AHB's VkImage + VkDeviceMemory and drop our AHB ref (active AND retired slots).
// Called from destroy() on the Java UI thread; safe there because the panel (and its external
// texture) is being torn down, so the render thread won't sample these again. Idempotent. Guards the
// GPU resources behind vkDeviceWaitIdle so nothing is freed in flight.
void ReleaseAllImports(OwvInstance* inst) {
    if (inst == nullptr) return;
    CacheLock lk;
    if (s_HaveDevice) {
        VkDevice dev = s_Inst.device;
        vkDeviceWaitIdle(dev);
        int n = 0;
        for (int i = 0; i < OWV_MAX_IMPORTS; ++i)
            if (inst->imports[i].state != SLOT_EMPTY) { FreeImported(dev, inst->imports[i]); n++; }
        OWV_LOGI("ReleaseAllImports: inst %p freed %d imported image(s)", (void*)inst, n);
    } else {
        for (int i = 0; i < OWV_MAX_IMPORTS; ++i) inst->imports[i] = ImportedAhb{};
    }
    inst->currentIndex = -1;
}

} // namespace

extern "C" {

void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unityInterfaces) {
    s_Unity = unityInterfaces;
    s_Graphics = s_Unity ? s_Unity->Get<IUnityGraphics>() : nullptr;
    OWV_LOGI("UnityPluginLoad: interfaces=%p graphics=%p renderer=%d",
             (void*)s_Unity, (void*)s_Graphics, s_Graphics ? (int)s_Graphics->GetRenderer() : -1);
    if (s_Graphics) s_Graphics->RegisterDeviceEventCallback(OnGfxDeviceEvent);
    // On Android the plugin is typically loaded lazily (first DllImport), AFTER the graphics device
    // is already initialized, so the Initialize event won't fire for us — capture it now too.
    CaptureVulkan();
}

void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload() {
    if (s_Graphics) s_Graphics->UnregisterDeviceEventCallback(OnGfxDeviceEvent);
    s_Unity = nullptr; s_Graphics = nullptr; s_Vulkan = nullptr; s_HaveDevice = false;
}

// --- B1a probes ---
int owv_native_renderer() { return s_Graphics ? (int)s_Graphics->GetRenderer() : -1; }
int owv_native_vulkan_ready() { if (!s_HaveDevice) CaptureVulkan(); return s_HaveDevice ? 1 : 0; }

// --- B3a: can Unity's VkDevice import AHardwareBuffers? ---
// Returns: 1 = yes (extension enabled, test import works), 0 = function not present (extension NOT
// enabled on Unity's device -> we must enable it via InterceptInitialization), negative = error.
int owv_native_probe_ahb_import() {
    if (!s_HaveDevice) { CaptureVulkan(); if (!s_HaveDevice) return -1; }
    PFN_vkGetInstanceProcAddr gipa = s_Inst.getInstanceProcAddr;
    if (gipa == nullptr) { OWV_LOGE("AHB probe: no getInstanceProcAddr"); return -2; }
    PFN_vkGetDeviceProcAddr gdpa = (PFN_vkGetDeviceProcAddr) gipa(s_Inst.instance, "vkGetDeviceProcAddr");
    if (gdpa == nullptr) { OWV_LOGE("AHB probe: no vkGetDeviceProcAddr"); return -3; }
    PFN_vkGetAndroidHardwareBufferPropertiesANDROID fn =
        (PFN_vkGetAndroidHardwareBufferPropertiesANDROID) gdpa(s_Inst.device, "vkGetAndroidHardwareBufferPropertiesANDROID");
    if (fn == nullptr) {
        OWV_LOGI("AHB probe: vkGetAndroidHardwareBufferPropertiesANDROID NOT available -> extension "
                 "not enabled on Unity's VkDevice; B3 will need InterceptInitialization");
        return 0;
    }
    AHardwareBuffer_Desc desc = {};
    desc.width = 16; desc.height = 16; desc.layers = 1;
    desc.format = AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM;
    desc.usage = AHARDWAREBUFFER_USAGE_GPU_SAMPLED_IMAGE;
    AHardwareBuffer* ahb = nullptr;
    if (AHardwareBuffer_allocate(&desc, &ahb) != 0 || ahb == nullptr) {
        OWV_LOGE("AHB probe: AHardwareBuffer_allocate failed");
        return -4;
    }
    VkAndroidHardwareBufferPropertiesANDROID props = {};
    props.sType = VK_STRUCTURE_TYPE_ANDROID_HARDWARE_BUFFER_PROPERTIES_ANDROID;
    VkResult r = fn(s_Inst.device, ahb, &props);
    AHardwareBuffer_release(ahb);
    if (r == VK_SUCCESS) {
        OWV_LOGI("AHB probe: import AVAILABLE on Unity's device (allocationSize=%llu memoryTypeBits=0x%x)",
                 (unsigned long long) props.allocationSize, props.memoryTypeBits);
        return 1;
    }
    OWV_LOGE("AHB probe: function present but call failed (VkResult=%d)", (int) r);
    return -5;
}

// --- B1b: native solid-color external texture ---

// Configure the plugin event so Unity grants exclusive graphics-queue access during our callback.
void owv_native_configure_event(int eventId) {
    if (s_Vulkan == nullptr) { OWV_LOGE("configure_event: no IUnityGraphicsVulkan"); return; }
    UnityVulkanPluginEventConfig cfg = {};
    cfg.renderPassPrecondition = kUnityVulkanRenderPass_EnsureOutside;
    cfg.graphicsQueueAccess = kUnityVulkanGraphicsQueueAccess_Allow;
    cfg.flags = kUnityVulkanEventConfigFlag_EnsurePreviousFrameSubmission | kUnityVulkanEventConfigFlag_ModifiesCommandBuffersState;
    s_Vulkan->ConfigureEvent(eventId, &cfg);
    OWV_LOGI("configure_event: eventId=%d configured for queue access", eventId);
}

// Set the test image size + clear color (call before issuing the render event).
void owv_native_set_test_image(int w, int h, float r, float g, float b, float a) {
    s_imgW = w; s_imgH = h; s_clear[0] = r; s_clear[1] = g; s_clear[2] = b; s_clear[3] = a;
}

// The function to hand to GL.IssuePluginEvent.
UnityRenderingEvent owv_native_get_render_event_func() { return OnRenderEvent; }

int owv_native_image_ready() { return s_imageReady ? 1 : 0; }

// --- B3b: current imported-AHB image, for CreateExternalTexture / UpdateExternalTexture ---
// Returns a VkImage* (pointer whose value is repointed each frame) for the given panel handle, or
// null until its first import. C# passes the per-panel handle it got from the Java bridge.
void* owv_native_get_current_image_ptr(jlong handle) {
    OwvInstance* inst = (OwvInstance*)(intptr_t)handle;
    if (inst == nullptr || inst->currentIndex < 0) return nullptr;
    return (void*)&inst->imports[inst->currentIndex].image;
}

// JNI: allocate a per-panel import instance (Tier B create) and return its handle (the struct ptr).
JNIEXPORT jlong JNICALL
Java_com_reidpersson_openwebview_OpenWebViewBridge_nativeCreateInstance(JNIEnv* /*env*/, jobject /*thiz*/) {
    return (jlong)(intptr_t)AllocInstance();
}

// JNI: free a panel's instance on destroy (releases all its images, then frees the slot).
JNIEXPORT void JNICALL
Java_com_reidpersson_openwebview_OpenWebViewBridge_nativeDestroyInstance(JNIEnv* /*env*/, jobject /*thiz*/, jlong handle) {
    OwvInstance* inst = (OwvInstance*)(intptr_t)handle;
    if (inst == nullptr) return;
    ReleaseAllImports(inst); // locks internally; leaves all slots EMPTY
    // Safe gap: between the two locks inst's slots are all EMPTY, so FreeRetiredImports no-ops on it.
    CacheLock lk;
    inst->inUse = false;
}

// JNI: the Java bridge passes each frame's HardwareBuffer here for the given panel handle (it holds
// it open only long enough for this call; we acquire our own AHB ref inside ImportAhb).
JNIEXPORT jlong JNICALL
Java_com_reidpersson_openwebview_OpenWebViewBridge_nativeImportAhb(JNIEnv* env, jobject /*thiz*/, jlong handle, jobject hardwareBuffer) {
    if (hardwareBuffer == nullptr) return 0;
    AHardwareBuffer* a = AHardwareBuffer_fromHardwareBuffer(env, hardwareBuffer);
    return ImportAhb((OwvInstance*)(intptr_t)handle, a) ? 1 : 0;
}

// JNI: destroy() also calls this to free a panel's imports (active + retired). nativeDestroyInstance
// covers it too, but keep it for symmetry / explicit teardown ordering.
JNIEXPORT void JNICALL
Java_com_reidpersson_openwebview_OpenWebViewBridge_nativeReleaseImages(JNIEnv* /*env*/, jobject /*thiz*/, jlong handle) {
    ReleaseAllImports((OwvInstance*)(intptr_t)handle);
}

// JNI: setSize() calls this on resize to RETIRE the old-size imports (UI thread, no Vulkan calls).
// The actual free happens later on the render thread via the OWV_EVENT_FREE_RETIRED plugin event,
// because Unity's render thread may still reference these images.
JNIEXPORT void JNICALL
Java_com_reidpersson_openwebview_OpenWebViewBridge_nativeRetireImages(JNIEnv* /*env*/, jobject /*thiz*/, jlong handle) {
    RetireActiveImports((OwvInstance*)(intptr_t)handle);
}

// Pointer to the VkImage handle for Texture2D.CreateExternalTexture (Vulkan wants a VkImage*).
// Null until the image is created/cleared.
void* owv_native_get_image_ptr() { return s_imageReady ? (void*)&s_image : nullptr; }

} // extern "C"
