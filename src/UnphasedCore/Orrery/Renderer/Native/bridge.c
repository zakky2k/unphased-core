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
#define SIDE 1024
typedef struct {
    WGPUInstance instance;
    WGPUAdapter adapter;
    WGPUDevice device;
    WGPUQueue queue;
    WGPUTexture color, depth;
    WGPUTextureView target, z;
    WGPUBuffer staging;
    WGPUSampler sampler;
    WGPURenderPipeline pipes[3]; // globe, ship, double-sided ship
    WGPUCommandEncoder encoder;
    WGPURenderPassEncoder pass;
    atomic_int failed, mapped;
} Context;
typedef struct {
    WGPUBuffer params, vertices;
    WGPUBindGroup group;
    int pipeline, count;
} Mesh;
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
static void lost(WGPUDevice const *d,WGPUDeviceLostReason reason,WGPUStringView msg,void *user,void *unused) {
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
static WGPUTexture texture(Context *c,int w,int h,WGPUTextureFormat format,WGPUTextureUsage use) {
    WGPUTextureDescriptor desc=WGPU_TEXTURE_DESCRIPTOR_INIT;
    desc.dimension=WGPUTextureDimension_2D;
    desc.size=(WGPUExtent3D){w,h,1}; desc.format=format; desc.usage=use;
    return wgpuDeviceCreateTexture(c->device,&desc);
}
API void closeGpu(Context *c) {
    if(c->pass) wgpuRenderPassEncoderRelease(c->pass);
    if(c->encoder) wgpuCommandEncoderRelease(c->encoder);
    for(int i=0;i<3;i++) if(c->pipes[i]) wgpuRenderPipelineRelease(c->pipes[i]);
    if(c->sampler) wgpuSamplerRelease(c->sampler);
    if(c->staging) wgpuBufferRelease(c->staging);
    if(c->target) wgpuTextureViewRelease(c->target);
    if(c->z) wgpuTextureViewRelease(c->z);
    if(c->color) wgpuTextureRelease(c->color);
    if(c->depth) wgpuTextureRelease(c->depth);
    if(c->queue) wgpuQueueRelease(c->queue);
    if(c->device) { wgpuDevicePoll(c->device,1,NULL); wgpuDeviceRelease(c->device); }
    if(c->adapter) wgpuAdapterRelease(c->adapter);
    if(c->instance) wgpuInstanceRelease(c->instance);
    free(c);
}
static WGPURenderPipeline pipeline(Context *c,int kind,const char *code) {
    WGPUShaderSourceWGSL source=WGPU_SHADER_SOURCE_WGSL_INIT;
    source.code=(WGPUStringView){code,strlen(code)};
    WGPUShaderModuleDescriptor mod=WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
    mod.nextInChain=&source.chain;
    WGPUShaderModule shader=wgpuDeviceCreateShaderModule(c->device,&mod);
    if(c->failed) { wgpuShaderModuleRelease(shader); return NULL; }
    WGPURenderPipelineDescriptor p=WGPU_RENDER_PIPELINE_DESCRIPTOR_INIT;
    p.vertex.module=shader;
    WGPUFragmentState f=WGPU_FRAGMENT_STATE_INIT;
    f.module=shader;
    WGPUColorTargetState target=WGPU_COLOR_TARGET_STATE_INIT;
    target.format=WGPUTextureFormat_RGBA8Unorm;
    f.targetCount=1; f.targets=&target; p.fragment=&f;
    WGPUVertexBufferLayout layout=WGPU_VERTEX_BUFFER_LAYOUT_INIT;
    WGPUVertexAttribute attr[3];
    WGPUDepthStencilState depth=WGPU_DEPTH_STENCIL_STATE_INIT;
    if(kind) {
        for(int i=0;i<3;i++){
            attr[i]=WGPU_VERTEX_ATTRIBUTE_INIT;
            attr[i].shaderLocation=i; attr[i].offset=i*12;
            attr[i].format=i==2?WGPUVertexFormat_Float32x2:WGPUVertexFormat_Float32x3;
        }
        layout.arrayStride=32; layout.attributeCount=3; layout.attributes=attr;
        p.vertex.bufferCount=1; p.vertex.buffers=&layout;
        p.primitive.cullMode=kind==1?WGPUCullMode_Back:WGPUCullMode_None;
        depth.format=WGPUTextureFormat_Depth24Plus;
        depth.depthWriteEnabled=WGPUOptionalBool_True;
        depth.depthCompare=WGPUCompareFunction_Less;
        p.depthStencil=&depth;
    }
    WGPURenderPipeline result=wgpuDeviceCreateRenderPipeline(c->device,&p);
    wgpuShaderModuleRelease(shader);
    return result;
}
API Context *openGpu(int lowPower,const char *globe,const char *ship,char *name) {
    Context *c=calloc(1,sizeof(Context));
    if(!c) return NULL;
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
    wgpuAdapterGetInfo(c->adapter,&info);
    snprintf(name,256,"%.*s backend=%d",(int)info.device.length,info.device.data,info.backendType);
    int match=info.backendType==opt.backendType;
    wgpuAdapterInfoFreeMembers(info);
    if(!match) goto fail;
    WGPUDeviceDescriptor req=WGPU_DEVICE_DESCRIPTOR_INIT;
    req.deviceLostCallbackInfo.callback=lost;
    req.deviceLostCallbackInfo.mode=WGPUCallbackMode_AllowProcessEvents;
    req.deviceLostCallbackInfo.userdata1=c;
    req.uncapturedErrorCallbackInfo.callback=error; req.uncapturedErrorCallbackInfo.userdata1=c;
    WGPURequestDeviceCallbackInfo dc=WGPU_REQUEST_DEVICE_CALLBACK_INFO_INIT;
    dc.mode=WGPUCallbackMode_AllowSpontaneous; dc.callback=deviceReady; dc.userdata1=c;
    wgpuAdapterRequestDevice(c->adapter,&req,dc);
    if(!c->device) goto fail;
    c->queue=wgpuDeviceGetQueue(c->device);
    for(int i=0;i<3;i++) {
        c->pipes[i]=pipeline(c,i,i?ship:globe);
        if(c->failed || !c->pipes[i]) goto fail;
    }
    WGPUSamplerDescriptor s=WGPU_SAMPLER_DESCRIPTOR_INIT;
    s.addressModeU=WGPUAddressMode_Repeat; s.minFilter=s.magFilter=WGPUFilterMode_Linear;
    c->sampler=wgpuDeviceCreateSampler(c->device,&s);
    c->color=texture(c,SIDE,SIDE,WGPUTextureFormat_RGBA8Unorm,WGPUTextureUsage_RenderAttachment|WGPUTextureUsage_CopySrc);
    c->depth=texture(c,SIDE,SIDE,WGPUTextureFormat_Depth24Plus,WGPUTextureUsage_RenderAttachment);
    c->target=wgpuTextureCreateView(c->color,NULL); c->z=wgpuTextureCreateView(c->depth,NULL);
    c->staging=buffer(c,SIDE*SIDE*4,WGPUBufferUsage_CopyDst|WGPUBufferUsage_MapRead);
    if(!c->failed) return c;
fail:
    closeGpu(c); return NULL;
}
API WGPUTextureView uploadGpu(Context *c,int w,int h,const unsigned char *pixels) {
    WGPUTexture t=texture(c,w,h,WGPUTextureFormat_RGBA8Unorm,WGPUTextureUsage_TextureBinding|WGPUTextureUsage_CopyDst);
    WGPUTexelCopyTextureInfo dst=WGPU_TEXEL_COPY_TEXTURE_INFO_INIT;
    dst.texture=t;
    WGPUTexelCopyBufferLayout layout=WGPU_TEXEL_COPY_BUFFER_LAYOUT_INIT;
    layout.bytesPerRow=4*w;
    WGPUExtent3D extent={w,h,1};
    wgpuQueueWriteTexture(c->queue,&dst,pixels,4ull*w*h,&layout,&extent);
    WGPUTextureView view=wgpuTextureCreateView(t,NULL);
    wgpuTextureRelease(t);
    return view;
}
API void releaseGpu(WGPUTextureView view) {wgpuTextureViewRelease(view);}
API Mesh *meshGpu(Context *c,int kind,WGPUTextureView base,WGPUTextureView normal,int count,const float *vertices) {
    Mesh *m=calloc(1,sizeof(Mesh));
    if(!m) return NULL;
    m->pipeline=kind; m->count=count;
    if(kind) {
        m->vertices=buffer(c,count*32,WGPUBufferUsage_Vertex|WGPUBufferUsage_CopyDst);
        wgpuQueueWriteBuffer(c->queue,m->vertices,0,vertices,count*32);
    }
    m->params=buffer(c,160,WGPUBufferUsage_Uniform|WGPUBufferUsage_CopyDst);
    WGPUBindGroupEntry e[4];
    for(int i=0;i<4;i++){e[i]=WGPU_BIND_GROUP_ENTRY_INIT; e[i].binding=i;}
    e[0].buffer=m->params; e[0].size=160;
    e[1].sampler=c->sampler; e[2].textureView=base; e[3].textureView=normal;
    WGPUBindGroupDescriptor d=WGPU_BIND_GROUP_DESCRIPTOR_INIT;
    d.layout=wgpuRenderPipelineGetBindGroupLayout(c->pipes[kind],0);
    d.entries=e; d.entryCount=kind?4:3;
    m->group=wgpuDeviceCreateBindGroup(c->device,&d);
    wgpuBindGroupLayoutRelease(d.layout);
    return m;
}
API void freeGpu(Mesh *m) {
    if(m->vertices) wgpuBufferRelease(m->vertices);
    wgpuBufferRelease(m->params); wgpuBindGroupRelease(m->group); free(m);
}
API int beginGpu(Context *c,int size,int ship) {
    if(size<1 || size>SIDE || c->failed) return 0;
    c->encoder=wgpuDeviceCreateCommandEncoder(c->device,NULL);
    WGPURenderPassColorAttachment color=WGPU_RENDER_PASS_COLOR_ATTACHMENT_INIT;
    color.view=c->target; color.loadOp=WGPULoadOp_Clear; color.storeOp=WGPUStoreOp_Store;
    WGPURenderPassDescriptor d=WGPU_RENDER_PASS_DESCRIPTOR_INIT;
    d.colorAttachmentCount=1; d.colorAttachments=&color;
    WGPURenderPassDepthStencilAttachment z=WGPU_RENDER_PASS_DEPTH_STENCIL_ATTACHMENT_INIT;
    z.view=c->z; z.depthLoadOp=WGPULoadOp_Clear; z.depthClearValue=1; z.depthStoreOp=WGPUStoreOp_Discard;
    if(ship) d.depthStencilAttachment=&z;
    c->pass=wgpuCommandEncoderBeginRenderPass(c->encoder,&d);
    wgpuRenderPassEncoderSetViewport(c->pass,0,0,size,size,0,1);
    return 1;
}
API void drawGpu(Context *c,Mesh *m,const float *params) {
    if(c->failed) return;
    wgpuQueueWriteBuffer(c->queue,m->params,0,params,160);
    if(c->failed) return;
    wgpuRenderPassEncoderSetPipeline(c->pass,c->pipes[m->pipeline]);
    wgpuRenderPassEncoderSetBindGroup(c->pass,0,m->group,0,NULL);
    if(m->vertices) wgpuRenderPassEncoderSetVertexBuffer(c->pass,0,m->vertices,0,WGPU_WHOLE_SIZE);
    wgpuRenderPassEncoderDraw(c->pass,m->count,1,0,0);
}
API int readGpu(Context *c,int size,unsigned char *out) {
    wgpuRenderPassEncoderEnd(c->pass); wgpuRenderPassEncoderRelease(c->pass); c->pass=NULL;
    WGPUTexelCopyTextureInfo src=WGPU_TEXEL_COPY_TEXTURE_INFO_INIT;
    src.texture=c->color;
    WGPUTexelCopyBufferInfo dst=WGPU_TEXEL_COPY_BUFFER_INFO_INIT;
    int stride=(size*4+255)&~255;
    dst.buffer=c->staging; dst.layout.bytesPerRow=stride;
    WGPUExtent3D extent={size,size,1};
    wgpuCommandEncoderCopyTextureToBuffer(c->encoder,&src,&dst,&extent);
    WGPUCommandBuffer cmd=c->failed?NULL:wgpuCommandEncoderFinish(c->encoder,NULL);
    wgpuCommandEncoderRelease(c->encoder); c->encoder=NULL;
    if(!cmd) return 0;
    if(!c->failed) wgpuQueueSubmit(c->queue,1,&cmd);
    wgpuCommandBufferRelease(cmd);
    if(c->failed) return 0;
    WGPUBufferMapCallbackInfo cb=WGPU_BUFFER_MAP_CALLBACK_INFO_INIT;
    cb.mode=WGPUCallbackMode_AllowProcessEvents; cb.callback=mapped; cb.userdata1=c;
    c->mapped=0;
    wgpuBufferMapAsync(c->staging,WGPUMapMode_Read,0,stride*size,cb);
    wgpuDevicePoll(c->device,1,NULL);
    if(c->mapped!=1) return 0;
    const unsigned char *pixels=wgpuBufferGetConstMappedRange(c->staging,0,stride*size);
    if(!pixels) return 0;
    for(int y=0;y<size;y++) memcpy(out+y*size*4,pixels+y*stride,size*4);
    wgpuBufferUnmap(c->staging);
    return !c->failed;
}
