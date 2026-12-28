// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// TerrainShadowRequest.Pack, shared variants. All heights and lengths in km.
struct Scene {
    view: vec4f, right: vec4f, up: vec4f, sun: vec4f,
    crop: vec4f, camera: vec4f, shape: vec4f, settings: vec4f, bounds: vec4f,
}
@group(0) @binding(0) var<uniform> scene: Scene;
@group(0) @binding(1) var<storage, read> dem: array<u32>;
@group(0) @binding(2) var<storage, read_write> mask: array<atomic<u32>>;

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


fn obstruction(arc:f32,n:vec3f,toward:vec3f,local:f32,tangent:f32)->f32{
    let sample=height(n*cos(arc)+toward*sin(arc));
    if sample==missing {return -1.;}
    let radius=scene.settings.x+sample;
    let horizontal=radius*sin(arc);
    let halfS=sin(.5*arc);
    return (sample-local-2.*radius*halfS*halfS-horizontal*tangent)/(horizontal*scene.view.w);
}

@group(0) @binding(3) var<storage,read_write> coarse:array<u32>;
// The native bridge binds the same pipeline twice, with a negative slot
// for the coarse pass. The second dispatch reads the completed coarse grid.
@compute @workgroup_size(8,8)
fn main(@builtin(global_invocation_id) id: vec3u) {
    if any(id.xy>=vec2u(scene.shape.xy)) {return;}
    let w=u32(scene.shape.x);
    let p=id.x+id.y*w;
    let first=scene.right.w<0.;
    if !first {
        let a=i32(coarse[p]);
        if id.x==0u || id.x==w-1u || id.y==0u || id.y==u32(scene.shape.y)-1u ||
            (abs(a-i32(coarse[p-1]))<48 && abs(a-i32(coarse[p+1]))<48 &&
             abs(a-i32(coarse[p-w]))<48 && abs(a-i32(coarse[p+w]))<48) {
            storeAlpha(p,u32(a));
            return;
        }
    }
    let q=vec2f(.25,.25);
    let r=vec2f(-.25,.25);
    let samples=array<vec2f,4>(-q,q,r,-r);
    var sum=0.;
    let rays=select(4u,1u,first);
    for(var i=0u;i<rays;i++){
        let offset=select(samples[i],vec2f(0.),first);
        sum+=fraction(vec2f(id.xy)+offset,select(.5,1.,first));
    }
    let alpha=u32(round(255*clamp(sum/f32(rays),0.,1.)));
    if first {coarse[p]=alpha;} else {storeAlpha(p,alpha);}
}
fn storeAlpha(p:u32,alpha:u32) {
    if alpha!=0u {atomicOr(&mask[p/4u],alpha<<(8u*(p%4u)));}
}

fn marginAt(p:vec2f,cap:i32,d:f32,origin:f32,mu:f32,local:f32,slope:f32)->f32 {
    let sample=chordHeight(p,cap);
    if sample==missing {return -1.;}
    let delta=d*(2.*origin*mu+d);
    let rise=delta/(sqrt(origin*origin+delta)+origin);
    return (sample-local-rise)/(d*slope);
}
// Walk both axes of a projected segment, visiting grid posts and the
// interior of diagonal crossings where bilinear interpolation can turn.
fn traceChord(p:vec2f,end:vec2f,cap:i32,d:f32,span:f32,origin:f32,mu:f32,local:f32,slope:f32)->f32 {
    var deepest=-1.;
    let delta=end-p;
    let steps=sign(delta);
    let speed=max(abs(delta),vec2f(1e-8));
    var next=select(fract(p),vec2f(1.)-fract(p),steps>vec2f(0.))/speed;
    next=select(next,vec2f(2.),steps==vec2f(0.));
    var prev=0.;
    for(var i=0;i<32;i++) {
        let at=min(1.,min(next.x,next.y));
        let q=p+at*delta;
        let v=marginAt(q,cap,d+at*span,origin,mu,local,slope);
        if v>=1. {return 1.;}
        deepest=max(deepest,v);
        if (at-prev)*min(speed.x,speed.y)>.2 {
            let mid=(at+prev)*.5;
            deepest=max(deepest,marginAt(p+mid*delta,cap,d+mid*span,origin,mu,local,slope));
            if deepest>=1. {return 1.;}
        }
        if at>=1. {break;}
        prev=at;
        if next.x<=next.y {next.x+=1./speed.x;} else {next.y+=1./speed.y;}
    }
    return deepest;
}
