// MPL-2.0
// Packed lunar DEMs encode 0.5 m per unsigned sample above the lunar datum.
// Float overview grids store km directly. North and south use polar stereographic coordinates.
@group(0) @binding(4) var<storage,read> northGrid:array<u32>;
@group(0) @binding(5) var<storage,read> southGrid:array<u32>;

fn unpackHeight(value:u32, index:u32)->f32 {
    return f32((value >> ((index & 1u)*16u)) & 65535u)*.0005;
}
fn node(p:vec2i, cap:i32)->f32 {
    if cap!=0 {
        let size=i32(scene.bounds.x);
        let q=clamp(p,vec2i(0),vec2i(size-1));
        let i=u32(q.y*size+q.x);
        if cap>0 {return unpackHeight(northGrid[i/2u],i);}
        return unpackHeight(southGrid[i/2u],i);
    }
    let w=i32(scene.shape.z);
    let i=u32(clamp(p.y,0,i32(scene.shape.w)-1)*w+(p.x+w)%w);
    if scene.bounds.w>0. {return bitcast<f32>(dem[i]);}
    return unpackHeight(dem[i/2u],i);
}
fn sampleGrid(pos:vec2f, cap:i32)->f32 {
    let p=vec2i(floor(pos));
    let f=fract(pos);
    return mix(mix(node(p,cap),node(p+vec2i(1,0),cap),f.x),
               mix(node(p+vec2i(0,1),cap),node(p+vec2i(1),cap),f.x),f.y);
}
fn capWeight(lat:f32)->f32 {
    if scene.bounds.x<=0. || scene.bounds.w>0. {return 0.;}
    return smoothstep(75.,79.,abs(degrees(lat)));
}
fn capRadius(lat:f32)->f32 {
    return 2.*scene.settings.y*tan((pi*.5-abs(lat))*.5);
}
fn capHeight(lat:f32,lon:f32)->f32 {
    let signY=select(-1,1,lat>=0.);
    let pos=scene.bounds.x*.5-.5+capRadius(lat)/scene.bounds.y*vec2f(sin(lon),cos(lon)*f32(signY));
    return sampleGrid(pos,signY);
}
fn coordinates(n:vec3f)->vec2f {
    let z=clamp(n.z,-1.,1.);
    return vec2f(pa(n.y,n.x),pa(z,sqrt(max(0.,1.-z*z))));
}
fn surface(ll:vec2f)->f32 {
    let pos=(vec2f(.5)+ll/vec2f(2.*pi,-pi))*scene.shape.zw-.5;
    let h=sampleGrid(vec2f(pos.x,clamp(pos.y,0.,scene.shape.w-1.)),0);
    let blend=capWeight(ll.y);
    if blend>0. {return mix(h,capHeight(ll.y,ll.x),blend);}
    return h;
}
fn height(n:vec3f)->f32 {return surface(coordinates(n));}
fn spacing(n:vec3f, distance:f32)->f32 {
    let w=capWeight(coordinates(n).y);
    if w>=1. {return scene.bounds.y;}
    if w>0. {return min(distance,scene.bounds.y);}
    return distance;
}
fn localIncidence(n:vec3f)->f32 {
    let ll=coordinates(n);
    let radius=scene.settings.y;
    let cell=radius*2.*pi/scene.shape.z;
    let dx=vec2f(pi/scene.shape.z,0.);
    let dy=vec2f(0.,.5*pi/scene.shape.w);
    var east=(surface(ll+dx)-surface(ll-dx))/(cell*max(.05,cos(ll.y)));
    var north=(surface(ll+dy)-surface(ll-dy))/cell;
    let blend=capWeight(ll.y);
    if blend>0. {
        let pitch=scene.bounds.y;
        let dl=min(pitch/max(1e-10,capRadius(ll.y)),pi/60.);
        let da=pitch/radius;
        let e=(capHeight(ll.y,ll.x+dl)-capHeight(ll.y,ll.x-dl))/(2.*max(pitch,radius*cos(ll.y)*dl));
        let h=(capHeight(ll.y+da,ll.x)-capHeight(ll.y-da,ll.x))/(2.*pitch);
        east=mix(east,e,blend);
        north=mix(north,h,blend);
    }
    let axis=vec3f(-sin(ll.x),cos(ll.x),0.);
    let slope=n-axis*clamp(east,-.75,.75)-cross(n,axis)*clamp(north,-.75,.75);
    return dot(normalize(slope),scene.sun.xyz);
}
fn incidenceAt(p:vec2f, fallback:f32)->f32 {
    if dot(p,p)>1. {return fallback;}
    return dot(normal(p),scene.sun.xyz);
}
fn fraction(xy:vec2f, footprint:f32)->f32 {
    let p=scene.crop.xy+(xy+.5)*scene.crop.zw;
    let r2=dot(p,p);
    if r2>1. {return 0.;}
    let pixel=max(scene.crop.z,scene.crop.w);
    let n=normal(p);
    let mu=dot(n,scene.sun.xyz);
    let solar=scene.view.w;
    var coverage=1.;
    if mu>scene.bounds.z && mu<2.*solar {
        let t=mu/sqrt(1.-mu*mu);
        let upper=(t+solar)/(1.-t*solar);
        if upper>=0. || scene.settings.x+height(n)>=scene.settings.x*sqrt(1.+upper*upper) {
            let local=localIncidence(n);
            if mu>0. || local>0. {
                let shadow=occlusion(n,mu,true);
                let shade=1.-(1.-shadow)*saturate(local*5.);
                coverage=mix(shade,shadow,smoothstep(0.,2.*solar,mu));
            }
        }
    } else if mu>0. {
        let emission=dot(n,scene.view.xyz)-1./scene.camera.x;
        var light=1.;
        if mu*max(emission,sqrt(pixel))<=6.*(scene.crop.z+scene.crop.w) {
            let dx=vec2f(scene.crop.z*.5,0.);
            let dy=vec2f(0.,scene.crop.w*.5);
            let edge=abs(incidenceAt(p+dx,mu)-incidenceAt(p-dx,mu))+abs(incidenceAt(p+dy,mu)-incidenceAt(p-dy,mu));
            if edge>1e-7 {light=smoothstep(0.,3.*edge,mu);}
        }
        coverage=1.-light*(1.-occlusion(n,mu,false));
    }
    return coverage*saturate((1.-sqrt(r2))/(pixel*footprint)+.5);
}
fn reflectance(mu:f32,emission:f32)->f32 {
    let light=max(0.,mu);
    return 1.55*light/(light+max(.025,emission))+.225*light;
}
@compute @workgroup_size(64)
fn slopes(@builtin(global_invocation_id) id:vec3u) {
    let i=id.x+id.y*65535u*64u;
    let w=u32(scene.shape.x);
    if i>=w*u32(scene.shape.y) {return;}
    let p=scene.crop.xy+(vec2f(vec2u(i%w,i/w))+.5)*scene.crop.zw;
    var gain=1.;
    if dot(p,p)<=1. {
        let n=normal(p);
        let mu=dot(n,scene.sun.xyz);
        let emission=dot(n,scene.view.xyz)-1./scene.camera.x;
        if mu>0. && emission>.06 {
            let raw=sqrt((.12+reflectance(localIncidence(n),emission))/(.12+reflectance(mu,emission)));
            gain+=(clamp(raw,.45,1.4)-1.)*saturate((emission-.06)*5.)*smoothstep(0.,2.*scene.view.w,mu);
        }
    }
    mask[i]=bitcast<u32>(gain);
}
