// MPL-2.0. D1 spacecraft materials, with WebGPU depth and derivative conventions.
struct Ship {
    center: vec4f, right: vec4f, up: vec4f, eye: vec4f,
    light: vec4f, tint: vec4f, material: vec4f
}
@group(0) @binding(0) var<uniform> s: Ship;
@group(0) @binding(1) var samp: sampler;
@group(0) @binding(2) var surface: texture_2d<f32>;
@group(0) @binding(3) var bump: texture_2d<f32>;
struct Vertex {
    @builtin(position) pos: vec4f, @location(0) point: vec3f,
    @location(1) n: vec3f, @location(2) uv: vec2f
}
@vertex fn vs(@location(0) pos: vec3f,@location(1) normal: vec3f,@location(2) uv: vec2f) -> Vertex {
    let p=(pos-s.center.xyz)/s.center.w;
    let clip=vec4f(dot(p,s.right.xyz)/1.12,dot(p,s.up.xyz)/1.12,.5-dot(p,s.eye.xyz)*.4,1.);
    return Vertex(clip,p,normal,uv);
}
@fragment fn fs(v: Vertex,@builtin(front_facing) front: bool) -> @location(0) vec4f {
    let base=s.tint.xyz*pow(textureSample(surface,samp,v.uv).rgb,vec3f(2.2));
    var n=normalize(v.n)*select(-1.,1.,front);
    let a=cross(-dpdy(v.point),n);
    let b=cross(n,dpdx(v.point));
    let t=a*dpdx(v.uv.x)-b*dpdy(v.uv.x);
    let bt=a*dpdx(v.uv.y)-b*dpdy(v.uv.y);
    let k=inverseSqrt(max(1.e-20,max(dot(t,t),dot(bt,bt))));
    let tex=textureSample(bump,samp,v.uv).rgb*2.-1.;
    if s.material.w>0. {
        n=normalize(mat3x3f(t*k,bt*k,n)*(tex*vec3f(s.material.zz,1.)));
    }
    let light=s.light.xyz;
    let eye=s.eye.xyz;
    let metal=s.material.x;
    let lit=max(0.,dot(n,light));
    let hemi=mix(vec3f(.127,.095,.068),vec3f(.69,.78,1.),n.y*.5+.5);
    var radiance=(1.-metal)*base*(1.25*hemi+2.45*vec3f(1.,.91,.77)*lit)/3.14159;
    let h=normalize(light+eye);
    let nv=max(dot(n,eye),.0001);
    let nh=max(dot(n,h),0.);
    let a2=pow(max(s.material.y,.08),4.);
    let denom=nh*nh*(a2-1.)+1.;
    let dist=a2/(3.14159265*denom*denom);
    let vis=.5/max(.0001,lit*sqrt(nv*nv*(1.-a2)+a2)+nv*sqrt(lit*lit*(1.-a2)+a2));
    let f0=mix(vec3f(.04),base,metal);
    let fresnel=mix(f0,vec3f(1.),pow(1.-clamp(dot(eye,h),0.,1.),5.));
    radiance+=2.45*vec3f(1.,.91,.77)*lit*fresnel*dist*vis;
    let x=radiance/.6;
    let mapped=(x*(x+.0245786)-.000090537)/(x*(.983729*x+.432951)+.238081);
    return vec4f(pow(clamp(mapped,vec3f(0.),vec3f(1.)),vec3f(1./2.2)),1.);
}
