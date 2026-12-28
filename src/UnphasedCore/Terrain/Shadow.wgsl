// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// TerrainShadowRequest.Pack, shared variants. All heights and lengths in km.
struct Scene {
    view: vec4f, right: vec4f, up: vec4f, sun: vec4f,
    crop: vec4f, camera: vec4f, shape: vec4f, settings: vec4f, bounds: vec4f,
}
@group(0) @binding(0) var<uniform> scene: Scene;
@group(0) @binding(1) var<storage, read> dem: array<u32>;
@group(0) @binding(2) var<storage, read_write> mask: array<u32>;

const missing = -1e6;
fn normal(p:vec2f)->vec3f {
    let r2 = dot(p,p);

    let cam = scene.camera;
    let s = r2*cam.y*cam.y;
    let axial = (cam.x*s + sqrt(1-r2))/(1+s);
    return scene.view.xyz*axial + (scene.right.xyz*p.x-scene.up.xyz*p.y)*((cam.x-axial)*cam.y);
}

fn occlusion(n:vec3f,mu:f32,signedHorizon:bool)->f32 {
    let cam=scene.camera;
    let local = height(n);
    if (local == missing) { return 0; }
    let radius = scene.settings.x;

    let cosine=sqrt(max(0.,1.-mu*mu));
    if cosine<1e-6 {return 0.;}
    let tangent=mu/cosine;
    let lower=tangent-scene.view.w;
    let room=(cam.w-local)/radius;
    if room<=0. && (!signedHorizon || lower>=0.) {return 0.;}
    var reach=min(0.12+max(0.,-2.*tangent),sqrt(lower*lower+2.*max(0.,room))-lower);
    if !signedHorizon {
        let low=max(0.,lower);
        reach=min(.12,2.*room/(sqrt(low*low+2.*room)+low));
    }
    let toward=(scene.sun.xyz-n*mu)/cosine;
    var deepest=-1.;
    var best=0.;
    var first=cam.z;
    if scene.settings.w>0. {
        let lon=pa(n.y,n.x);
        let east=vec3f(-sin(lon),cos(lon),0.);
        let north=cross(n,east);
        let cell=scene.settings.y*(2.*pi)/scene.shape.z;
        let columns=cell*max(.001,sqrt(max(0.,1.-n.z*n.z)))/max(.001,abs(dot(toward,east)));
        let rows=cell/max(.001,abs(dot(toward,north)));
        let floorKm=max(.03,max(scene.crop.z,scene.crop.w)*.5*radius);
        if floorKm<cam.z*radius {first=clamp(spacing(n,min(columns,rows)),floorKm,cam.z*radius)/radius;}
    }
    let near=scene.settings.z/radius;
    for(var arc=first;arc<=reach;arc+=select(cam.z,first,arc<near)){
        let candidate=obstruction(arc,n,toward,local,tangent);
        if candidate>=1. {return 1.;}
        if candidate>deepest {deepest=candidate;best=arc;}
    }
    let stride=select(cam.z,first,best<near);
    if scene.settings.w>0. && best>stride {
        deepest=max(deepest,obstruction(best-.5*stride,n,toward,local,tangent));
        if best+.5*stride<=reach {deepest=max(deepest,obstruction(best+.5*stride,n,toward,local,tangent));}
    }
    if deepest>=1. {return 1.;}
    if (deepest <= -1) { return 0; }
    return 0.5+(asin(deepest)+deepest*sqrt(1-deepest*deepest))/3.14159265359;
}


@compute @workgroup_size(64)
fn main(@builtin(global_invocation_id) id: vec3u) {
    let index=id.x+id.y*65535u*64u;
    let width=u32(scene.shape.x);
    let count=width*u32(scene.shape.y);
    if index*4u>=count {return;}
    var packed=0u;
    for(var i=0u;i<4u;i++) {
        let p=index*4u+i;
        if p<count {
            let v=refined(p,width,count);
            packed |= u32(round(255*clamp(v,0.0,1.0)))<<(8u*i);
        }
    }
    mask[index]=packed;
}

fn obstruction(arc:f32,n:vec3f,toward:vec3f,local:f32,tangent:f32)->f32{
    let sample=height(n*cos(arc)+toward*sin(arc));
    if sample==missing {return -1.;}
    let radius=scene.settings.x+sample;
    let horizontal=radius*sin(arc);
    let halfS=sin(.5*arc);
    return (sample-local-2.*radius*halfS*halfS-horizontal*tangent)/(horizontal*scene.view.w);
}

const pi=3.141592653589793;
fn pa(y:f32,x:f32)->f32{
    let ax=abs(x);let ay=abs(y);
    let r=min(ax,ay)/max(max(ax,ay),1e-30);
    let shift=r>.41421356237;
    let t=select(r,(r-1.)/(r+1.),shift);
    let q=t*t;
    let p=1.+q*(-1./3.+q*(1./5.+q*(-1./7.+q*(1./9.+q*(-1./11.+q*(1./13.+q*(-1./15.+q/17.)))))));
    var a=t*p+select(0.,pi*.25,shift);
    if ay>ax {a=pi*.5-a;}
    if x<0. {a=pi-a;}
    return select(a,-a,y<0.);
}

@group(0) @binding(3) var<storage,read_write> coarse:array<u32>;
@compute @workgroup_size(64)
fn start(@builtin(global_invocation_id) id: vec3u) {
    let index=id.x+id.y*65535u*64u;
    let w=u32(scene.shape.x);
    if index>=w*u32(scene.shape.y) {return;}
    coarse[index]=u32(round(255*clamp(fraction(vec2f(vec2u(index%w,index/w)),1.),0.,1.)));
}
fn refined(p:u32,w:u32,count:u32)->f32{
    let a=i32(coarse[p]);
    if p%w==0 || p%w==w-1 || p<w || p>=count-w ||
        (abs(a-i32(coarse[p-1]))<48 && abs(a-i32(coarse[p+1]))<48 &&
        abs(a-i32(coarse[p-w]))<48 && abs(a-i32(coarse[p+w]))<48){
        return f32(a)/255.;
    }
    let xy=vec2f(vec2u(p%w,p/w));
    let q=vec2f(.25,.25);
    let r=vec2f(-.25,.25);
    return .25*(fraction(xy-q,.5)+fraction(xy+q,.5)+fraction(xy+r,.5)+fraction(xy-r,.5));
}
