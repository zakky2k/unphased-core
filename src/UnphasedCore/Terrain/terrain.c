// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
#include "wgpu.h"
#include <stdlib.h>
#include <stdio.h>
#include <string.h>
#include <stdatomic.h>
#ifdef _WIN32
#define API __declspec(dllexport)
#else
#define API __attribute__((visibility("default")))
#endif
// WebGPU exposes the PCI ID and adapter class but no Vulkan handle. Query the
// process heap budget from the system loader and reject ambiguous matches.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan_core.h>

// Some integrated drivers report zero process usage from an independent
// Vulkan instance. Keep an allocation floor across terrain and photo sessions.
// Conservatively combine all devices of each requested hardware class.
static _Atomic(uint64_t) resident[2];

typedef struct {
    int integrated;
    uint64_t held;
    HMODULE loader;
    VkInstance instance;
    VkPhysicalDevice gpu;
    PFN_vkDestroyInstance destroy;
    PFN_vkGetPhysicalDeviceMemoryProperties2 query;
} Memory;

static int supportsBudget(PFN_vkEnumerateDeviceExtensionProperties list, VkPhysicalDevice gpu) {
    uint32_t count=0;
    if(list(gpu,NULL,&count,NULL)!=VK_SUCCESS || !count) return 0;
    VkExtensionProperties *extensions=calloc(count,sizeof(*extensions));
    if(!extensions) return 0;
    int supported=0;
    if(list(gpu,NULL,&count,extensions)==VK_SUCCESS)
        for(uint32_t i=0;i<count;i++)
            if(!strcmp(extensions[i].extensionName,VK_EXT_MEMORY_BUDGET_EXTENSION_NAME)) supported=1;
    free(extensions);
    return supported;
}

static int budgetAdapter(Memory *m,uint32_t vendor,uint32_t device,int lowPower) {
    m->integrated=!!lowPower;
    m->loader=LoadLibraryExW(L"vulkan-1.dll",NULL,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(!m->loader) return 0;
    #define LOAD_VK(name) (PFN_##name)GetProcAddress(m->loader,#name)
    PFN_vkCreateInstance create=LOAD_VK(vkCreateInstance);
    PFN_vkEnumeratePhysicalDevices enumerate=LOAD_VK(vkEnumeratePhysicalDevices);
    PFN_vkGetPhysicalDeviceProperties properties=LOAD_VK(vkGetPhysicalDeviceProperties);
    PFN_vkEnumerateDeviceExtensionProperties list=LOAD_VK(vkEnumerateDeviceExtensionProperties);
    m->destroy=LOAD_VK(vkDestroyInstance);
    m->query=LOAD_VK(vkGetPhysicalDeviceMemoryProperties2);
    #undef LOAD_VK
    if(!create || !enumerate || !properties || !list || !m->destroy || !m->query) return 0;
    VkApplicationInfo app={.sType=VK_STRUCTURE_TYPE_APPLICATION_INFO,.apiVersion=VK_API_VERSION_1_1};
    VkInstanceCreateInfo desc={.sType=VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,.pApplicationInfo=&app};
    VkInstance instance;
    if(create(&desc,NULL,&instance)!=VK_SUCCESS) return 0;
    m->instance=instance;
    uint32_t count=0;
    if(enumerate(instance,&count,NULL)!=VK_SUCCESS || !count) return 0;
    VkPhysicalDevice *devices=calloc(count,sizeof(*devices));
    if(!devices) return 0;
    VkPhysicalDeviceType type=lowPower?VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU:VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU;
    if(enumerate(instance,&count,devices)==VK_SUCCESS)
        for(uint32_t i=0;i<count;i++) {
            VkPhysicalDeviceProperties props;
            properties(devices[i],&props);
            if(props.vendorID!=vendor || props.deviceID!=device) continue;
            if(m->gpu || props.deviceType!=type) { m->gpu=NULL; break; }
            m->gpu=devices[i];
        }
    free(devices);
    return m->gpu && supportsBudget(list,m->gpu);
}

// Never pool budgets. Select the local heap used for GPU-only buffer storage,
// ignoring small host-mappable apertures on adapters with separate heaps.
static int memoryBudget(Memory *m,uint64_t *budget,uint64_t *usage) {
    VkPhysicalDeviceMemoryBudgetPropertiesEXT info={
        .sType=VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_BUDGET_PROPERTIES_EXT};
    VkPhysicalDeviceMemoryProperties2 result={
        .sType=VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_PROPERTIES_2,.pNext=&info};
    m->query(m->gpu,&result);
    VkPhysicalDeviceMemoryProperties *p=&result.memoryProperties;
    uint32_t heap=UINT32_MAX,local=0,count=0;
    for(uint32_t i=0;i<p->memoryHeapCount;i++) {
        if(!(p->memoryHeaps[i].flags&VK_MEMORY_HEAP_DEVICE_LOCAL_BIT)) continue;
        local=i;
        count++;
        for(uint32_t j=0;j<p->memoryTypeCount;j++) {
            VkMemoryType t=p->memoryTypes[j];
            if(t.heapIndex!=i || !(t.propertyFlags&VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT) ||
               (t.propertyFlags&VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT)) continue;
            if(heap!=UINT32_MAX) return 0;
            heap=i;
            break;
        }
    }
    if(count==1) heap=local;
    if(heap==UINT32_MAX || !info.heapBudget[heap] || info.heapBudget[heap]>p->memoryHeaps[heap].size) return 0;
    *budget=info.heapBudget[heap];
    uint64_t floor=atomic_load(&resident[m->integrated]);
    *usage=info.heapUsage[heap]>floor?info.heapUsage[heap]:floor;
    if(m->integrated) {
        MEMORYSTATUSEX host={.dwLength=sizeof(host)};
        if(!GlobalMemoryStatusEx(&host)) return 0;
        uint64_t room=host.ullAvailPhys<host.ullAvailPageFile?host.ullAvailPhys:host.ullAvailPageFile;
        if(*usage<*budget && *budget-*usage>room) *budget=*usage+room;
    }
    return 1;
}

typedef struct {
    WGPUInstance instance;
    WGPUAdapter adapter;
    WGPUDevice device;
    WGPUQueue queue;

    WGPUComputePipeline pipes[2];
    WGPUBuffer grid[3],params[4],out,tmp,staging;
    size_t sizes[3],capacity,gridBytes;
    Memory memory;
    int lunar;
    WGPUBuffer banks[33], feedback;
    uint32_t vendor;
    atomic_int failed,mapped;
} Context;
static int fits(Context *c, size_t extra) {
    uint64_t budget,usage;
    if(!memoryBudget(&c->memory,&budget,&usage)) return 0;
    uint64_t limit=budget-budget/4;
    return usage<=limit && extra<=limit-usage && limit-usage-extra>=(128ull<<20);
}

static void adapterReady(WGPURequestAdapterStatus status,WGPUAdapter a,WGPUStringView msg,void *user,void *unused) {
    if (status==WGPURequestAdapterStatus_Success) ((Context*)user)->adapter=a;
    else fprintf(stderr,"Adapter: %.*s\n",(int)msg.length,msg.data);
}
static void deviceReady(WGPURequestDeviceStatus status,WGPUDevice d,WGPUStringView msg,void *user,void *unused) {
    if (status==WGPURequestDeviceStatus_Success) ((Context*)user)->device=d;
    else fprintf(stderr,"Device: %.*s\n",(int)msg.length,msg.data);
}
static void error(WGPUDevice const *d,WGPUErrorType type,WGPUStringView msg,void *user,void *unused) {
    ((Context*)user)->failed=1;
    fprintf(stderr,"WebGPU error: %.*s\n",(int)msg.length,msg.data);
}
static void lost(WGPUDevice const *device, WGPUDeviceLostReason reason, WGPUStringView msg, void *user, void *unused) {
    ((Context*)user)->failed=1;
}
static void mapped(WGPUMapAsyncStatus status,WGPUStringView msg,void *user,void *unused) {
    ((Context*)user)->mapped=status==WGPUMapAsyncStatus_Success ? 1 : -1;
}
static WGPUBuffer buffer(Context *c,size_t n,WGPUBufferUsage use) {
    WGPUBufferDescriptor desc=WGPU_BUFFER_DESCRIPTOR_INIT;
    desc.size=n; desc.usage=use;
    // Reserve before allocating so concurrent sessions see pending growth.
    atomic_fetch_add(&resident[c->memory.integrated],n);
    WGPUBuffer b=fits(c,0)?wgpuDeviceCreateBuffer(c->device,&desc):NULL;
    if(!b || c->failed) {
        if(b) wgpuBufferRelease(b);
        atomic_fetch_sub(&resident[c->memory.integrated],n);
        return NULL;
    }
    c->memory.held+=n;
    return b;
}

static void releaseBuffer(Context *c,WGPUBuffer b) {
    if(!b) return;
    uint64_t n=wgpuBufferGetSize(b);
    wgpuBufferRelease(b);
    c->memory.held-=n;
    atomic_fetch_sub(&resident[c->memory.integrated],n);
}

API void closeTerrain(Context *c){
    if (!c) return;
    if(c->memory.instance) c->memory.destroy(c->memory.instance,NULL);
    if(c->memory.loader) FreeLibrary(c->memory.loader);
    for(int i=0;i<2;i++)if(c->pipes[i])wgpuComputePipelineRelease(c->pipes[i]);
    for(int i=0;i<3;i++)if(c->grid[i])wgpuBufferRelease(c->grid[i]);
    for(int i=0;i<4;i++)if(c->params[i])wgpuBufferRelease(c->params[i]);
    if(c->out)wgpuBufferRelease(c->out);
    if(c->tmp)wgpuBufferRelease(c->tmp);
    if(c->staging)wgpuBufferRelease(c->staging);
    for (int i=0; i<33; i++) if (c->banks[i]) wgpuBufferRelease(c->banks[i]);
    if (c->feedback) wgpuBufferRelease(c->feedback);
    if(c->queue) wgpuQueueRelease(c->queue);
    if(c->device) { wgpuDevicePoll(c->device,1,NULL); wgpuDeviceRelease(c->device); }
    if(c->adapter) wgpuAdapterRelease(c->adapter);
    if(c->instance) wgpuInstanceRelease(c->instance);
    atomic_fetch_sub(&resident[c->memory.integrated],c->memory.held);
    free(c);
}

API unsigned terrainVersion(void) { return 4; }

API Context *openTerrain(int lowPower,int lunar,size_t bytes,const char* code,char* name){
    if (!code || !name || !bytes || bytes > (512ull << 20)) return NULL;
    Context *c=calloc(1,sizeof(Context));
    if(!c) return NULL;
    c->lunar=lunar;
    WGPUInstanceExtras extras={0};
    extras.chain.sType=(WGPUSType)WGPUSType_InstanceExtras;
    extras.backends=WGPUInstanceBackend_Vulkan;
    WGPUInstanceDescriptor instance=WGPU_INSTANCE_DESCRIPTOR_INIT;
    instance.nextInChain=&extras.chain;

    c->instance=wgpuCreateInstance(&instance);
    if(!c->instance) goto fail;
    WGPURequestAdapterOptions opt=WGPU_REQUEST_ADAPTER_OPTIONS_INIT;
    opt.backendType=WGPUBackendType_Vulkan;
    opt.powerPreference=lowPower?WGPUPowerPreference_LowPower:WGPUPowerPreference_HighPerformance;
    // wgpu-native 29 resolves adapter and device requests inline.
    WGPURequestAdapterCallbackInfo ac=WGPU_REQUEST_ADAPTER_CALLBACK_INFO_INIT;
    ac.mode=WGPUCallbackMode_AllowSpontaneous; ac.callback=adapterReady; ac.userdata1=c;
    wgpuInstanceRequestAdapter(c->instance,&opt,ac);
    if(!c->adapter) goto fail;
    WGPUAdapterInfo info=WGPU_ADAPTER_INFO_INIT;
    if(wgpuAdapterGetInfo(c->adapter,&info)!=WGPUStatus_Success) goto fail;
    snprintf(name,256,"%.*s backend=%d",(int)info.device.length,info.device.data,info.backendType);

    int match=info.backendType==opt.backendType && info.adapterType==(lowPower?WGPUAdapterType_IntegratedGPU:WGPUAdapterType_DiscreteGPU);
    c->vendor=info.vendorID;
    if(match) match=budgetAdapter(&c->memory,info.vendorID,info.deviceID,lowPower);
    wgpuAdapterInfoFreeMembers(info);
    if(!match || !fits(c,bytes))goto fail;
    WGPUDeviceDescriptor req=WGPU_DEVICE_DESCRIPTOR_INIT;

    WGPULimits limits=WGPU_LIMITS_INIT;
    limits.maxStorageBufferBindingSize=limits.maxBufferSize=512ull<<20;
    req.requiredLimits=&limits;
    req.deviceLostCallbackInfo.callback=lost;
    req.deviceLostCallbackInfo.mode=WGPUCallbackMode_AllowProcessEvents;
    req.deviceLostCallbackInfo.userdata1=c;
    req.uncapturedErrorCallbackInfo.callback=error; req.uncapturedErrorCallbackInfo.userdata1=c;
    WGPURequestDeviceCallbackInfo dc=WGPU_REQUEST_DEVICE_CALLBACK_INFO_INIT;
    dc.mode=WGPUCallbackMode_AllowSpontaneous; dc.callback=deviceReady; dc.userdata1=c;
    wgpuAdapterRequestDevice(c->adapter,&req,dc);
    if(!c->device) goto fail;
    c->queue=wgpuDeviceGetQueue(c->device);
    if (!c->queue || c->failed) goto fail;
    WGPUShaderSourceWGSL source=WGPU_SHADER_SOURCE_WGSL_INIT;
    source.code=(WGPUStringView){code,strlen(code)};
    WGPUShaderModuleDescriptor mod=WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    mod.nextInChain=&source.chain;
    WGPUShaderModule shader=wgpuDeviceCreateShaderModule(c->device,&mod);

    if(!shader)goto fail;
    for(int i=0;i<(lunar==1?2:1);i++){
        WGPUComputePipelineDescriptor p=WGPU_COMPUTE_PIPELINE_DESCRIPTOR_INIT;
        p.compute.module=shader;
        p.compute.entryPoint=lunar==2?(WGPUStringView){"photo",5}:(WGPUStringView){i?"slopes":"main",i?6:4};
        c->pipes[i]=wgpuDeviceCreateComputePipeline(c->device,&p);
        if(!c->pipes[i] || c->failed){c->failed=1;break;}
    }
    wgpuShaderModuleRelease(shader);
    if(c->failed)goto fail;
    // A planetary batch can hold two grids. Each needs its own coarse
    // and refinement constants until the command buffer has completed.
    for(int i=0;i<(lunar==2?1:lunar?2:4);i++){
        c->params[i]=buffer(c,lunar==2?192:144,WGPUBufferUsage_Uniform|WGPUBufferUsage_CopyDst);
        if(!c->params[i] || c->failed)goto fail;
    }
    return c;
fail:closeTerrain(c); return NULL;
}
// A block maximum bounds all bilinear samples whose four posts lie in that block.
// Append the small index once per immutable planetary grid, outside the height plane.
API int uploadTerrain(Context*c,unsigned i,const void* ptr,size_t n,unsigned width,unsigned height){
    if (!c || i>(c->lunar?2:1) || c->failed || c->grid[i] || !ptr || !n || n%4 ||
        n>(512ull<<20)-c->sizes[0]-c->sizes[1]-c->sizes[2]) return 0;
    if (!c->lunar && (width>16384 || height>16384 || n!=4ull*width*height)) return 0;
    size_t columns=(width+15)/16;
    size_t blocks=c->lunar?0:columns*((height+15)/16);
    size_t bytes=n+blocks*sizeof(float);
    if (bytes>(512ull<<20)-c->gridBytes || !fits(c,bytes)) return 0;
    c->gridBytes+=bytes;
    c->sizes[i]=n;
    c->grid[i]=buffer(c,bytes,WGPUBufferUsage_Storage|WGPUBufferUsage_CopyDst);
    if (!c->grid[i] || c->failed) return 0;
    wgpuQueueWriteBuffer(c->queue,c->grid[i],0,ptr,n);
    if(c->failed) return 0;
    if (blocks) {
        float *maxima=malloc(blocks*sizeof(float));
        if (!maxima) return 0;
        for (size_t j=0;j<blocks;j++) maxima[j]=-1e6f;
        const float *grid=ptr;
        for (unsigned y=0;y<height;y++) {
            float *row=maxima+(y/16)*columns;
            for (unsigned x=0;x<width;x++) {
                float v=grid[y*width+x];
                if (v>row[x/16]) row[x/16]=v;
            }
        }
        wgpuQueueWriteBuffer(c->queue,c->grid[i],n,maxima,blocks*sizeof(float));
        free(maxima);
    }
    return !c->failed;
}
// WebGPU can return a non-null command buffer and also report device loss.
// Stop at the first failed command and discard the whole incomplete frame.
static int submit(Context *c,WGPUCommandEncoder enc) {
    WGPUCommandBuffer cmd=c->failed?NULL:wgpuCommandEncoderFinish(enc,NULL);
    wgpuCommandEncoderRelease(enc);
    if(!cmd) return 0;
    if(!c->failed) wgpuQueueSubmit(c->queue,1,&cmd);
    wgpuCommandBufferRelease(cmd);
    return !c->failed;
}

API int renderTerrain(Context*c,int count,const float* scene, unsigned char* dst,size_t pixels,int slopes){
    if(!c||c->failed||count<1||count>2||!pixels||pixels>9000000 || c->lunar==2 || (slopes&&!c->lunar) || (c->lunar&&count!=1)||!dst||!scene)return 0;
    size_t stride=slopes?pixels*4:((pixels+3)&~(size_t)3);
    for(int i=0;i<count;i++){
        const float *s=scene+36*i;
        if (c->lunar) {
            if (!c->grid[0] || s[24]*s[25]!=pixels || s[7]!=0) return 0;
        } else if((s[7]!=0 && s[7]!=1)||!c->grid[(int)scene[i*36+7]]||s[24]*s[25]!=pixels||s[26]*s[27]*4!=c->sizes[(int)scene[i*36+7]] || !(s[22]>=1e-5f))return 0;
    }
    size_t capacity=(pixels+3)&~(size_t)3;
    if (!fits(c,capacity>c->capacity?capacity*12:0)) return 0;
    if(c->capacity<capacity){
        releaseBuffer(c,c->out);
        releaseBuffer(c,c->tmp);
        releaseBuffer(c,c->staging);
        c->capacity=0;
        c->out=buffer(c,capacity*4,WGPUBufferUsage_Storage|WGPUBufferUsage_CopySrc|WGPUBufferUsage_CopyDst);
        c->tmp=buffer(c,capacity*4,WGPUBufferUsage_Storage);
        c->staging=buffer(c,capacity*4,WGPUBufferUsage_MapRead|WGPUBufferUsage_CopyDst);
        if(!c->out||!c->tmp||!c->staging||c->failed)return 0;
        c->capacity=capacity;
    }
    WGPUCommandEncoder enc=wgpuDeviceCreateCommandEncoder(c->device,NULL);
    if (!enc) return 0;
    for(int i=0;i<count;i++){
        // The slot indexes the native binding. After binding, reuse its
        // uniform word to distinguish the two passes of the shadow shader.
        if(!slopes){
            float coarse[36];
            memcpy(coarse,scene+36*i,sizeof(coarse));
            coarse[7]=-1;
            wgpuQueueWriteBuffer(c->queue,c->params[2*i],0,coarse,sizeof(coarse));
        }
        if(!c->failed) wgpuQueueWriteBuffer(c->queue,c->params[2*i+1],0,scene+36*i,144);
        if(c->failed) {wgpuCommandEncoderRelease(enc);return 0;}
        WGPUBuffer list[]={NULL,c->grid[(int)scene[i*36+7]],c->out,c->tmp,
            c->grid[1]?c->grid[1]:c->grid[0],c->grid[2]?c->grid[2]:c->grid[0]};
        // Independent edge rays can run in parallel. Each lane owns one byte.
        if (!slopes) wgpuCommandEncoderClearBuffer(enc,c->out,0,stride);
        for(int j=slopes?1:0;j<2;j++){
            list[0]=c->params[2*i+j];
            WGPUBindGroupEntry e[6];
            unsigned n=0;
            for(int k=0;k<(c->lunar?6:4);k++){
                if(slopes && k==3)continue;
                e[n]=(WGPUBindGroupEntry)WGPU_BIND_GROUP_ENTRY_INIT;
                e[n].binding=k;e[n].buffer=list[k];e[n].size=wgpuBufferGetSize(list[k]);n++;
            }
            WGPUBindGroupDescriptor d=WGPU_BIND_GROUP_DESCRIPTOR_INIT;
            d.layout=wgpuComputePipelineGetBindGroupLayout(c->pipes[slopes?1:0],0);
            d.entryCount=n;d.entries=e;
            WGPUBindGroup group=wgpuDeviceCreateBindGroup(c->device,&d);
            WGPUComputePassEncoder pass=wgpuCommandEncoderBeginComputePass(enc,NULL);
            wgpuComputePassEncoderSetPipeline(pass,c->pipes[slopes?1:0]);
            wgpuComputePassEncoderSetBindGroup(pass,0,group,0,NULL);
            unsigned w=(unsigned)scene[i*36+24], h=(unsigned)scene[i*36+25];
            wgpuComputePassEncoderDispatchWorkgroups(pass,(w+7)/8,(h+7)/8,1);
            wgpuComputePassEncoderEnd(pass);wgpuComputePassEncoderRelease(pass);
            wgpuBindGroupRelease(group);wgpuBindGroupLayoutRelease(d.layout);
        }
        wgpuCommandEncoderCopyBufferToBuffer(enc,c->out,0,c->staging,stride*i,stride);
    }
    if(!submit(c,enc)) return 0;
    WGPUBufferMapCallbackInfo cb=WGPU_BUFFER_MAP_CALLBACK_INFO_INIT;
    cb.mode=WGPUCallbackMode_AllowProcessEvents; cb.callback=mapped; cb.userdata1=c;
    c->mapped=0;
    wgpuBufferMapAsync(c->staging,WGPUMapMode_Read,0,stride*count,cb);
    wgpuDevicePoll(c->device,1,NULL);
    wgpuInstanceProcessEvents(c->instance);
    if(c->mapped!=1) return 0;
    const unsigned char *pixelsPtr=wgpuBufferGetConstMappedRange(c->staging,0,stride*count);

    if(!pixelsPtr){wgpuBufferUnmap(c->staging);return 0;}
    if(slopes) pixels*=4;
    for(int i=0;i<count;i++)memcpy(dst+i*pixels,pixelsPtr+i*stride,pixels);
    wgpuBufferUnmap(c->staging);return !c->failed;
}

// Photo banks are addressed by opaque indices. Slot zero is the nonresident sentinel.
#define TILE_BYTES (512ull * 512 * 4)
API uint32_t photoVendor(Context *c) { return c->vendor; }

API int photoBudget(Context *c, uint64_t *budget, uint64_t *usage) {
    return c && c->lunar==2 && !c->failed && budget && usage && memoryBudget(&c->memory,budget,usage);
}

API int photoBank(Context *c, unsigned id, unsigned count) {
    if (!c || c->lunar!=2 || id>32 || count>512) return 0;
    if (id) {
        if (count) return 0;
        releaseBuffer(c,c->banks[id]);
        c->banks[id]=NULL;
        return 1;
    }
    if (!count || c->failed || !fits(c,count*TILE_BYTES)) return 0;
    for (id=1; id<=32; id++) {
        if (c->banks[id]) continue;
        c->banks[id]=buffer(c,count*TILE_BYTES,WGPUBufferUsage_Storage|WGPUBufferUsage_CopyDst|WGPUBufferUsage_CopySrc);
        return c->banks[id] && !c->failed ? id : 0;
    }
    return 0;
}

static int validTile(Context *c,unsigned bank,unsigned slot) {
    return bank && bank<=32 && c->banks[bank] && slot<wgpuBufferGetSize(c->banks[bank])/TILE_BYTES;
}

API int photoTile(Context *c,unsigned dst,unsigned at,unsigned src,unsigned from,const void *data) {
    if (!c || c->lunar!=2 || c->failed || !validTile(c,dst,at)) return 0;
    if (data) {
        wgpuQueueWriteBuffer(c->queue,c->banks[dst],at*TILE_BYTES,data,TILE_BYTES);
    } else {
        if (src==dst || !validTile(c,src,from)) return 0;
        WGPUCommandEncoder enc=wgpuDeviceCreateCommandEncoder(c->device,NULL);
        if (!enc) return 0;
        wgpuCommandEncoderCopyBufferToBuffer(enc,c->banks[src],from*TILE_BYTES,c->banks[dst],at*TILE_BYTES,TILE_BYTES);
        return submit(c,enc);
    }
    return !c->failed;
}

static int reservePhoto(Context *c,WGPUBuffer *b,size_t n,WGPUBufferUsage usage) {
    if (*b && wgpuBufferGetSize(*b)>=n) return 1;
    if (!fits(c,n)) return 0;
    releaseBuffer(c,*b);
    *b=buffer(c,n,usage);
    return *b && !c->failed;
}

// Scene, page descriptions, tone/region lookup, slot table, resident pixels, requests, image.
API int photoPass(Context *c,const float *scene,const void *maps,size_t mapBytes,
                  const void *lookup,size_t lookupBytes,const void *slots,size_t slotBytes,
                  unsigned bank,unsigned w,unsigned h,void *dst,size_t bytes) {
    if (!c || c->lunar!=2 || c->failed || !w || !h || w>4096 || h>4096 || !dst ||
        !bytes || bytes>64ull<<20 || bank>32 || (bank && !c->banks[bank])) return 0;
    int discover=scene[44]!=0;
    if (!discover && bytes!=(size_t)w*h*4) return 0;
    const void *data[]={maps,lookup,slots};
    size_t sizes[]={mapBytes,lookupBytes,slotBytes};
    for (int i=0;i<3;i++) {
        if (!sizes[i] || sizes[i]>64ull<<20 || !data[i] ||
            !reservePhoto(c,&c->grid[i],sizes[i],WGPUBufferUsage_Storage|WGPUBufferUsage_CopyDst)) return 0;
        wgpuQueueWriteBuffer(c->queue,c->grid[i],0,data[i],sizes[i]);
        if(c->failed) return 0;
    }
    if (!reservePhoto(c,&c->tmp,4,WGPUBufferUsage_Storage) ||
        !reservePhoto(c,&c->feedback,discover?bytes:4,WGPUBufferUsage_Storage|WGPUBufferUsage_CopyDst|WGPUBufferUsage_CopySrc) ||
        !reservePhoto(c,&c->out,discover?4:bytes,WGPUBufferUsage_Storage|WGPUBufferUsage_CopySrc) ||
        !reservePhoto(c,&c->staging,bytes,WGPUBufferUsage_MapRead|WGPUBufferUsage_CopyDst)) return 0;
    wgpuQueueWriteBuffer(c->queue,c->params[0],0,scene,192);
    if(c->failed) return 0;
    WGPUBuffer list[]={c->params[0],c->grid[0],c->grid[1],c->grid[2],bank?c->banks[bank]:c->tmp,c->feedback,c->out};
    WGPUBindGroupEntry entries[7];
    for (int i=0;i<7;i++) {
        entries[i]=(WGPUBindGroupEntry)WGPU_BIND_GROUP_ENTRY_INIT;
        entries[i].binding=i;
        entries[i].buffer=list[i];
        entries[i].size=wgpuBufferGetSize(list[i]);
    }
    WGPUBindGroupDescriptor d=WGPU_BIND_GROUP_DESCRIPTOR_INIT;
    d.layout=wgpuComputePipelineGetBindGroupLayout(c->pipes[0],0);
    if (!d.layout) return 0;
    d.entries=entries;
    d.entryCount=7;
    WGPUBindGroup group=wgpuDeviceCreateBindGroup(c->device,&d);
    wgpuBindGroupLayoutRelease(d.layout);
    if (!group) return 0;
    WGPUCommandEncoder enc=wgpuDeviceCreateCommandEncoder(c->device,NULL);
    if (!enc) {wgpuBindGroupRelease(group);return 0;}
    if (discover) wgpuCommandEncoderClearBuffer(enc,c->feedback,0,bytes);
    WGPUComputePassEncoder pass=wgpuCommandEncoderBeginComputePass(enc,NULL);
    if (!pass) {wgpuCommandEncoderRelease(enc);wgpuBindGroupRelease(group);return 0;}
    wgpuComputePassEncoderSetPipeline(pass,c->pipes[0]);
    wgpuComputePassEncoderSetBindGroup(pass,0,group,0,NULL);
    wgpuComputePassEncoderDispatchWorkgroups(pass,(w+7)/8,(h+7)/8,1);
    wgpuComputePassEncoderEnd(pass);
    wgpuComputePassEncoderRelease(pass);
    wgpuBindGroupRelease(group);
    wgpuCommandEncoderCopyBufferToBuffer(enc,discover?c->feedback:c->out,0,c->staging,0,bytes);
    if(!submit(c,enc)) return 0;
    WGPUBufferMapCallbackInfo cb=WGPU_BUFFER_MAP_CALLBACK_INFO_INIT;
    cb.mode=WGPUCallbackMode_AllowProcessEvents;
    cb.callback=mapped;
    cb.userdata1=c;
    c->mapped=0;
    wgpuBufferMapAsync(c->staging,WGPUMapMode_Read,0,bytes,cb);
    wgpuDevicePoll(c->device,1,NULL);
    wgpuInstanceProcessEvents(c->instance);
    if (c->mapped!=1) return 0;
    const void *pixels=wgpuBufferGetConstMappedRange(c->staging,0,bytes);
    if (pixels) memcpy(dst,pixels,bytes);
    wgpuBufferUnmap(c->staging);
    return pixels && !c->failed;
}
