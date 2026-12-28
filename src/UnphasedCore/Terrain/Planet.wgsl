// MPL-2.0
fn node(x: i32, y: i32) -> f32 {
    let w = i32(scene.shape.z);
    let col = select(clamp(x, 0, w-1), (x+w)%w, scene.up.w != 0);
    let bits = dem[min(y, i32(scene.shape.w)-1)*w+col];
    // Test the representation before arithmetic. Fast math may elide NaN tests.
    if ((bits & 0x7f800000u) == 0x7f800000u) { return missing; }
    return bitcast<f32>(bits);
}

fn height(p: vec3f) -> f32 {
    let b = scene.bounds;

    let zc=clamp(p.z,-1.,1.);
    let u=.5+pa(p.y,p.x)/(2.*pi);
    let v=.5-pa(zc,sqrt(max(0.,1.-zc*zc)))/pi;
    let offset=vec2f(fract(u-.5-b.x/360.)*360.,b.w-(.5-v)*180.);
    let cell=offset/(b.zw-b.xy);
    if any(cell<vec2f(0)) || any(cell>vec2f(1)){return missing;}
    let uv=cell*scene.shape.zw-.5;
    let pos = vec2f(select(clamp(uv.x,0.0,scene.shape.z-1),uv.x,scene.up.w!=0),
                    clamp(uv.y,0.0,scene.shape.w-1));
    let i = vec2i(floor(pos));
    let f = fract(pos);
    let z = vec4f(node(i.x,i.y),node(i.x+1,i.y),node(i.x,i.y+1),node(i.x+1,i.y+1));
    if (any(z == vec4f(missing))) { return missing; }
    return mix(mix(z.x,z.y,f.x), mix(z.z,z.w,f.x), f.y);
}

fn spacing(n:vec3f, distance:f32)->f32 {return distance;}
fn fraction(xy:vec2f, footprint:f32)->f32 {
    let point=scene.crop.xy+(xy+.5)*scene.crop.zw;
    if dot(point,point)>1. {return 0.;}
    let n=normal(point);
    let mu=dot(n,scene.sun.xyz);
    if mu<=scene.sun.w || mu>=.7 {return 0.;}
    return occlusion(n,mu,true);
}
