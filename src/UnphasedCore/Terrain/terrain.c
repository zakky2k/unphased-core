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
#define COBJMACROS
#include <dxgi1_4.h>

// Until the Vulkan adapter exposes a LUID, reject ambiguous vendor/device pairs.
static IDXGIAdapter3 *budgetAdapter(UINT vendor, UINT device) {
    IDXGIFactory1 *factory = NULL;
    IDXGIAdapter3 *match = NULL;
    if (FAILED(CreateDXGIFactory1(&IID_IDXGIFactory1, (void**)&factory))) return NULL;
    for (UINT i = 0;; i++) {
        IDXGIAdapter1 *adapter = NULL;
        HRESULT hr = IDXGIFactory1_EnumAdapters1(factory, i, &adapter);
        if (hr == DXGI_ERROR_NOT_FOUND) break;
        if (FAILED(hr)) goto fail;
        DXGI_ADAPTER_DESC1 desc;
        hr = IDXGIAdapter1_GetDesc1(adapter, &desc);
        if (SUCCEEDED(hr) && desc.VendorId == vendor && desc.DeviceId == device)
            hr = match ? E_FAIL : IDXGIAdapter1_QueryInterface(adapter, &IID_IDXGIAdapter3, (void**)&match);
        IDXGIAdapter1_Release(adapter);
        if (FAILED(hr)) goto fail;
    }
    IDXGIFactory1_Release(factory);
    return match;
fail:
    if (match) IDXGIAdapter3_Release(match);
    IDXGIFactory1_Release(factory);
    return NULL;
}

typedef struct {
    WGPUInstance instance;
    WGPUAdapter adapter;
    WGPUDevice device;
    WGPUQueue queue;

    WGPUComputePipeline pipes[3];
    WGPUBuffer grid[3],params[2],out,tmp,staging;
    size_t sizes[3],capacity;
    IDXGIAdapter3 *memory;
    int lunar;
    atomic_int failed,mapped;
} Context;
static int fits(Context *c, size_t extra) {
    DXGI_QUERY_VIDEO_MEMORY_INFO info;
    if (!c->memory || FAILED(IDXGIAdapter3_QueryVideoMemoryInfo(c->memory, 0,
            DXGI_MEMORY_SEGMENT_GROUP_LOCAL, &info))) return 0;
    return info.CurrentUsage + extra + (128ull << 20) <= info.Budget - info.Budget / 4;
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
    return wgpuDeviceCreateBuffer(c->device,&desc);
}

API void closeTerrain(Context *c){
    if (!c) return;
    if(c->memory) IDXGIAdapter3_Release(c->memory);
    for(int i=0;i<3;i++){
        if(c->pipes[i])wgpuComputePipelineRelease(c->pipes[i]);
        if(c->grid[i])wgpuBufferRelease(c->grid[i]);
        if(i<2 && c->params[i])wgpuBufferRelease(c->params[i]);
    }
    if(c->out)wgpuBufferRelease(c->out);
    if(c->tmp)wgpuBufferRelease(c->tmp);
    if(c->staging)wgpuBufferRelease(c->staging);
    if(c->queue) wgpuQueueRelease(c->queue);
    if(c->device) { wgpuDevicePoll(c->device,1,NULL); wgpuDeviceRelease(c->device); }
    if(c->adapter) wgpuAdapterRelease(c->adapter);
    if(c->instance) wgpuInstanceRelease(c->instance);
    free(c);
}

API unsigned terrainVersion(void) { return 1; }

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
    if(match) c->memory=budgetAdapter(info.vendorID,info.deviceID);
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
    for(int i=0;i<(lunar?3:2);i++){
        WGPUComputePipelineDescriptor p=WGPU_COMPUTE_PIPELINE_DESCRIPTOR_INIT;
        p.compute.module=shader;
        p.compute.entryPoint=(WGPUStringView){i==2?"slopes":i?"main":"start",i==2?6:i?4:5};
        c->pipes[i]=wgpuDeviceCreateComputePipeline(c->device,&p);
        if(!c->pipes[i] || c->failed){c->failed=1;break;}
        if(i<2)c->params[i]=buffer(c,144,WGPUBufferUsage_Uniform|WGPUBufferUsage_CopyDst);
    }
    wgpuShaderModuleRelease(shader);
    if(!c->failed && c->params[0] && c->params[1])return c;
fail:closeTerrain(c); return NULL;
}
API int uploadTerrain(Context*c,unsigned i,const void* ptr,size_t n){
    if(!c||i>(c->lunar?2:1)||c->failed||c->grid[i]||!ptr||!n||n%4||n>(512ull<<20)-c->sizes[0]-c->sizes[1]-c->sizes[2]||!fits(c,n))return 0;
    c->sizes[i]=n;
    c->grid[i]=buffer(c,n,WGPUBufferUsage_Storage|WGPUBufferUsage_CopyDst);
    if(!c->grid[i] || c->failed)return 0;
    wgpuQueueWriteBuffer(c->queue,c->grid[i],0,ptr,n);
    return !c->failed;
}
API int renderTerrain(Context*c,int count,const float* scene, unsigned char* dst,size_t pixels,int slopes){
    if(!c||c->failed||count<1||count>2||!pixels||pixels>9000000 || (slopes&&!c->lunar) || (c->lunar&&count!=1)||!dst||!scene)return 0;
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
        if(c->out)wgpuBufferRelease(c->out);
        if(c->tmp)wgpuBufferRelease(c->tmp);
        if(c->staging)wgpuBufferRelease(c->staging);
        c->out=buffer(c,capacity*4,WGPUBufferUsage_Storage|WGPUBufferUsage_CopySrc);
        c->tmp=buffer(c,capacity*4,WGPUBufferUsage_Storage);
        c->staging=buffer(c,capacity*4,WGPUBufferUsage_MapRead|WGPUBufferUsage_CopyDst);
        if(!c->out||!c->tmp||!c->staging||c->failed)return 0;
        c->capacity=capacity;
    }
    WGPUCommandEncoder enc=wgpuDeviceCreateCommandEncoder(c->device,NULL);
    if (!enc) return 0;
    for(int i=0;i<count;i++){
        wgpuQueueWriteBuffer(c->queue,c->params[i],0,scene+36*i,144);
        WGPUBuffer list[]={c->params[i],c->grid[(int)scene[i*36+7]],c->out,c->tmp,
            c->grid[1]?c->grid[1]:c->grid[0],c->grid[2]?c->grid[2]:c->grid[0]};
        for(int j=slopes?2:0;j<(slopes?3:2);j++){
            WGPUBindGroupEntry e[6];
            unsigned n=0;
            for(int k=0;k<(c->lunar?6:4);k++){
                if((!j&&k==2)||(j==2&&k==3))continue;
                e[n]=(WGPUBindGroupEntry)WGPU_BIND_GROUP_ENTRY_INIT;
                e[n].binding=k;e[n].buffer=list[k];e[n].size=wgpuBufferGetSize(list[k]);n++;
            }
            WGPUBindGroupDescriptor d=WGPU_BIND_GROUP_DESCRIPTOR_INIT;
            d.layout=wgpuComputePipelineGetBindGroupLayout(c->pipes[j],0);
            d.entryCount=n;d.entries=e;
            WGPUBindGroup group=wgpuDeviceCreateBindGroup(c->device,&d);
            WGPUComputePassEncoder pass=wgpuCommandEncoderBeginComputePass(enc,NULL);
            wgpuComputePassEncoderSetPipeline(pass,c->pipes[j]);
            wgpuComputePassEncoderSetBindGroup(pass,0,group,0,NULL);
            unsigned block=j==1?256:64;
            unsigned groups=(unsigned)((pixels+block-1)/block);
            wgpuComputePassEncoderDispatchWorkgroups(pass,groups>65535?65535:groups,(groups+65534)/65535,1);
            wgpuComputePassEncoderEnd(pass);wgpuComputePassEncoderRelease(pass);
            wgpuBindGroupRelease(group);wgpuBindGroupLayoutRelease(d.layout);
        }
        wgpuCommandEncoderCopyBufferToBuffer(enc,c->out,0,c->staging,stride*i,stride);
    }
    WGPUCommandBuffer cmd=wgpuCommandEncoderFinish(enc,NULL);
    wgpuCommandEncoderRelease(enc);
    if (!cmd) return 0;
    wgpuQueueSubmit(c->queue,1,&cmd); wgpuCommandBufferRelease(cmd);
    if(c->failed) return 0;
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
