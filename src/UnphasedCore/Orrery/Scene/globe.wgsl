// MPL-2.0. Uniform layout is ten 16-byte slots on both hosts.
struct Globe {
    east: vec4f, north: vec4f, prime: vec4f, light: vec4f,
    casters: array<vec4f,4>, spread: vec4f, flags: vec4f
}
@group(0) @binding(0) var<uniform> g: Globe;
@group(0) @binding(1) var linearSampler: sampler;
@group(0) @binding(2) var surface: texture_2d<f32>;

struct Vertex { @builtin(position) pos: vec4f, @location(0) disc: vec2f }
@vertex fn vs(@builtin(vertex_index) i: u32) -> Vertex {
    let d = vec2f(select(-1.,3.,i==1u),select(-1.,3.,i==2u));
    return Vertex(vec4f(d,0.,1.),d);
}
@fragment fn fs(v: Vertex) -> @location(0) vec4f {
    // Optional affine projection of the cached ring profile in device pixels.
    if g.flags.z > 0. {
        let q = vec3f(v.pos.xy,1.);
        let uv = vec2f(dot(q,g.east.xyz),dot(q,g.north.xyz));
        if any(uv < vec2f(0.)) || any(uv >= vec2f(1.)) { discard; }
        return textureSampleLevel(surface,linearSampler,uv,0.);
    }
    let z2 = 1. - dot(v.disc,v.disc);
    if z2 < 0. { discard; }
    let n = vec3f(v.disc,sqrt(z2));
    let u = .5 + atan2(dot(n,g.east.xyz),dot(n,g.prime.xyz))/6.28318530718;
    let t = .5 - asin(clamp(dot(n,g.north.xyz),-1.,1.))/3.14159265359;
    var sun = max(0.,dot(n,g.light.xyz));
    for(var i=0u;i<u32(g.flags.y);i++) {
        let delta = g.casters[i].xyz-n;
        let along = dot(delta,g.light.xyz);
        if along > 0. {
            let lateral = length(delta-along*g.light.xyz);
            sun *= clamp(.5+(lateral-g.casters[i].w)/(2.*g.spread[i]),0.,1.);
        }
    }
    let rgb = textureSampleLevel(surface,linearSampler,vec2f(u,t),0.).rgb;
    return vec4f(rgb*select(.19+.81*sun,1.,g.flags.x>0.),1.);
}
