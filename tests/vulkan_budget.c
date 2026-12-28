// SPDX-License-Identifier: MPL-2.0
// Compile the production decisions unchanged. Replace only driver and OS calls.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include "wgpu.h"
#include <assert.h>
#include <stdint.h>

static FARPROC lookup(const char *name);
static int failAllocation, hostAvailable = 1;
static uint64_t physical, commit;
static BOOL hostStatus(MEMORYSTATUSEX *s) {
    s->ullAvailPhys = physical;
    s->ullAvailPageFile = commit;
    return hostAvailable;
}
static WGPUBuffer allocate(const WGPUBufferDescriptor *desc) {
    return failAllocation ? NULL : (WGPUBuffer)(uintptr_t)desc->size;
}
#define LoadLibraryExW(...) ((HMODULE)1)
#define GetProcAddress(module, name) lookup(name)
#define FreeLibrary(module) ((void)0)
#define GlobalMemoryStatusEx hostStatus
#define wgpuDeviceCreateBuffer(device, desc) allocate(desc)
#define wgpuBufferGetSize(buffer) ((uint64_t)(uintptr_t)(buffer))
#define wgpuBufferRelease(buffer) ((void)0)
#include "../src/UnphasedCore/Terrain/terrain.c"

#define MiB (1ull << 20)
static VkPhysicalDeviceMemoryProperties heaps;
static uint64_t budgets[2], driverUsage;
static unsigned devices = 1;
static int extension = 1, enumerationError, integrated;

static VKAPI_ATTR VkResult VKAPI_CALL createInstance(const VkInstanceCreateInfo *info,
        const VkAllocationCallbacks *allocator, VkInstance *instance) {
    *instance = (VkInstance)1;
    return VK_SUCCESS;
}
static VKAPI_ATTR void VKAPI_CALL destroyInstance(VkInstance instance, const VkAllocationCallbacks *allocator) {}
static VKAPI_ATTR VkResult VKAPI_CALL enumerateDevices(VkInstance instance, uint32_t *count, VkPhysicalDevice *list) {
    if (enumerationError) return VK_ERROR_INITIALIZATION_FAILED;
    if (list) for (unsigned i = 0; i < devices; ++i) list[i] = (VkPhysicalDevice)(uintptr_t)(i+1);
    *count = devices;
    return VK_SUCCESS;
}
static VKAPI_ATTR void VKAPI_CALL properties(VkPhysicalDevice device, VkPhysicalDeviceProperties *out) {
    out->vendorID = 10;
    out->deviceID = 20;
    out->deviceType = integrated ? VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU : VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU;
}
static VKAPI_ATTR VkResult VKAPI_CALL extensions(VkPhysicalDevice device, const char *layer,
        uint32_t *count, VkExtensionProperties *out) {
    *count = 1;
    if (out) strcpy(out->extensionName, extension ? VK_EXT_MEMORY_BUDGET_EXTENSION_NAME : "unrelated");
    return VK_SUCCESS;
}
static VKAPI_ATTR void VKAPI_CALL query(VkPhysicalDevice device, VkPhysicalDeviceMemoryProperties2 *out) {
    VkPhysicalDeviceMemoryBudgetPropertiesEXT *info = out->pNext;
    assert(info->sType == VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_BUDGET_PROPERTIES_EXT);
    out->memoryProperties = heaps;
    for (int i = 0; i < 2; i++) {
        info->heapBudget[i] = budgets[i];
        info->heapUsage[i] = driverUsage;
    }
}
static FARPROC lookup(const char *name) {
    if (!strcmp(name, "vkCreateInstance")) return (FARPROC)createInstance;
    if (!strcmp(name, "vkDestroyInstance")) return (FARPROC)destroyInstance;
    if (!strcmp(name, "vkEnumeratePhysicalDevices")) return (FARPROC)enumerateDevices;
    if (!strcmp(name, "vkGetPhysicalDeviceProperties")) return (FARPROC)properties;
    if (!strcmp(name, "vkEnumerateDeviceExtensionProperties")) return (FARPROC)extensions;
    if (!strcmp(name, "vkGetPhysicalDeviceMemoryProperties2")) return (FARPROC)query;
    return NULL;
}
static int selectAdapter(int lowPower) {
    Memory m = {0};
    return budgetAdapter(&m, 10, 20, lowPower);
}
static Context *session(int lowPower, int lunar) {
    Context *c = calloc(1, sizeof(*c));
    c->lunar = lunar;
    c->memory.integrated = lowPower;
    c->memory.query = query;
    return c;
}
int main(void) {
#ifdef NDEBUG
#error Budget tests require active assertions
#endif
    assert(selectAdapter(0) && !selectAdapter(1));
    integrated = 1;
    assert(selectAdapter(1));
    extension = 0;
    assert(!selectAdapter(1));
    extension = 1;
    devices = 2;
    assert(!selectAdapter(1));
    devices = 1;
    enumerationError = 1;
    assert(!selectAdapter(1));

    Context *photo = session(0, 2), *uma = session(1, 2), *terrain = session(0, 1);
    uint64_t budget, used;
    assert(!photoBudget(photo, &budget, &used));
    heaps.memoryHeapCount = 1;
    heaps.memoryHeaps[0] = (VkMemoryHeap){1024*MiB, VK_MEMORY_HEAP_DEVICE_LOCAL_BIT};
    assert(!photoBudget(photo, &budget, &used));
    budgets[0] = 1024*MiB+1;
    assert(!photoBudget(photo, &budget, &used));
    budgets[0] = 1024*MiB;
    heaps.memoryHeapCount = heaps.memoryTypeCount = 2;
    heaps.memoryHeaps[1] = heaps.memoryHeaps[0];
    budgets[1] = 256*MiB;
    heaps.memoryTypes[0] = (VkMemoryType){VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, 0};
    heaps.memoryTypes[1] = (VkMemoryType){VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, 1};
    assert(!photoBudget(photo, &budget, &used));
    heaps.memoryTypes[1].propertyFlags |= VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT;
    assert(photoBudget(photo, &budget, &used) && budget == 1024*MiB);

    driverUsage = 512*MiB;
    assert(fits(photo, 128*MiB) && !fits(photo, 128*MiB+1));
    driverUsage = 1025*MiB;
    assert(!fits(photo, 0));
    driverUsage = 0;
    physical = 800*MiB;
    commit = 700*MiB;
    assert(photoBudget(uma, &budget, &used) && budget == commit);
    physical = 600*MiB;
    assert(photoBudget(uma, &budget, &used) && budget == physical);
    hostAvailable = 0;
    assert(!photoBudget(uma, &budget, &used));
    hostAvailable = 1;

    failAllocation = 1;
    assert(!photoBank(photo, 0, 64));
    assert(photoBudget(photo, &budget, &used) && !used);
    failAllocation = 0;
    int bank = photoBank(photo, 0, 64);
    assert(bank);
    terrain->grid[0] = buffer(terrain, 32*MiB, WGPUBufferUsage_Storage);
    assert(photoBudget(photo, &budget, &used) && used == 96*MiB);
    assert(photoBudget(uma, &budget, &used) && !used);
    assert(photoBank(photo, bank, 0));
    assert(photoBudget(photo, &budget, &used) && used == 32*MiB);
    closeTerrain(terrain);
    assert(photoBudget(photo, &budget, &used) && !used);
    assert(photoBank(photo, 0, 64));
    closeTerrain(photo);
    assert(!atomic_load(&resident[0]));
    closeTerrain(uma);
    puts("Vulkan budget policy passed with simulated driver responses.");
    return 0;
}
