# Native render plugin for OpenWebView Tier B. Built by Unity's Gradle via externalNativeBuild
# (see ../../build.gradle). Produces libopenwebview_native.so, loaded from C# by [DllImport].
cmake_minimum_required(VERSION 3.22.1)
project(openwebview_native LANGUAGES C CXX)

add_library(openwebview_native SHARED
    openwebview_native.cpp
    owv_render_vulkan.cpp)

# Unity PluginAPI headers (IUnityGraphicsVulkan.h etc.) are vendored under Unity/.
target_include_directories(openwebview_native PRIVATE ${CMAKE_CURRENT_SOURCE_DIR})

# The plugin doesn't use C++ exceptions/RTTI; disabling them keeps it self-contained (no C++ unwinder
# dependency, e.g. __gxx_personality_v0) — std::mutex/lock_guard still work (they just abort on the
# never-hit error paths instead of throwing).
target_compile_options(openwebview_native PRIVATE -fno-exceptions -fno-rtti)

# android/log.h + Vulkan (B1b creates a VkImage and clears it via vk* calls). Vulkan headers come
# from the NDK sysroot; libvulkan is the loader.
find_library(log-lib log)
find_library(vulkan-lib vulkan)
find_library(android-lib android) # AHardwareBuffer_allocate / _release
target_link_libraries(openwebview_native ${log-lib} ${vulkan-lib} ${android-lib})
