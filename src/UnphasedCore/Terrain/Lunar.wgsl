// MPL-2.0
// Packed lunar DEMs encode 0.5 m per unsigned sample above the lunar datum.
// Float overview grids store km directly. North and south use polar stereographic coordinates.
@group(0) @binding(4) var<storage,read> northGrid:array<u32>;
@group(0) @binding(5) var<storage,read> southGrid:array<u32>;

fn unpackHeight(value:u32, index:u32)->f32 {
    return f32((value >> ((index & 1u)*16u)) & 65535u)*.0005;
}
fn terrainWord(i:u32,cap:i32)->u32 {
    if cap==0 {return dem[i];}
    if cap>0 {return northGrid[i];}
    return southGrid[i];
}
// See VulkanTerrain.PackHeights. Decode a block-relative integer before converting
// to km so every interpolated sample uses the same posts as the raw grid.
fn packedNode(q:vec2i,width:i32,cap:i32)->f32 {
    if !compressedHeights {
        let i=u32(q.y*width+q.x);
        return unpackHeight(terrainWord(i/2u,cap),i);
    }
    let header=2u*(u32(q.y/8)*u32(width/8)+u32(q.x/8));
    let descriptor=terrainWord(header+1u,cap);
    let bits=descriptor>>16u;
    let low=descriptor&65535u;
    let offset=u32((q.y&7)*8+(q.x&7))*bits;
    let word=select(0u,terrainWord(header,cap)+offset/32u,bits!=0u);
    let shift=offset&31u;
    let crosses=bits+shift>32u;
    let spill=terrainWord(word+u32(crosses),cap)<<((32u-shift)&31u);
    let residual=(terrainWord(word,cap)>>shift)|select(0u,spill,crosses);
    return f32(low+(residual&((1u<<bits)-1u)))*.0005;
}
fn node(p:vec2i, cap:i32)->f32 {
    if cap!=0 {
        let size=i32(scene.bounds.x);
        let q=clamp(p,vec2i(0),vec2i(size-1));
        return packedNode(q,size,cap);
    }
    let w=i32(scene.shape.z);
    let q=vec2i((p.x+w)%w,clamp(p.y,0,i32(scene.shape.w)-1));
    if scene.bounds.w>0. {return bitcast<f32>(dem[u32(q.y*w+q.x)]);}
    return packedNode(q,w,0);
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
    return vec2f(pa(n.y,n.x),pa(z,length(n.xy)));
}
fn surface(ll:vec2f)->f32 {
    let pos=(vec2f(.5)+ll/vec2f(2.*pi,-pi))*scene.shape.zw-.5;
    let h=sampleGrid(vec2f(pos.x,clamp(pos.y,0.,scene.shape.w-1.)),0);
    let blend=capWeight(ll.y);
    if blend>0. {return mix(h,capHeight(ll.y,ll.x),blend);}
    return h;
}
fn height(n:vec3f)->f32 {
    // At high latitudes avoid reconstructing a tiny polar radius from 1-z*z.
    if hasCaps() && abs(n.z)>.982 {
        return sampleGrid(polarPosition(n),select(-1,1,n.z>=0.));
    }
    if !hasCaps() && abs(n.z)>.9 {
        let distance=pa(length(n.xy),abs(n.z))/pi;
        let uv=vec2f(.5+pa(n.y,n.x)/(2.*pi),select(distance,1.-distance,n.z<0.));
        let pos=uv*scene.shape.zw-.5;
        return sampleGrid(vec2f(pos.x,clamp(pos.y,0.,scene.shape.w-1.)),0);
    }
    return surface(coordinates(n));
}
fn hasCaps()->bool {return scene.bounds.x>0. && scene.bounds.w==0.;}
fn chordHeight(p:vec2f,cap:i32)->f32 {return sampleGrid(p,cap);}
fn polarPosition(n:vec3f)->vec2f {
    let scale=(2.*scene.settings.y/scene.bounds.y)/(length(n)+abs(n.z));
    return scene.bounds.x*.5-.5+scale*vec2f(n.y,n.x*sign(n.z));
}
// Only sunlit rays use this bound. Rise is convex with derivative at
// least mu, and mu exceeds the solar slope here, so the height needed
// to match the best margin cannot decrease beyond the segment start.
fn rayFloor(d:f32,local:f32,r:f32,mu:f32,slope:f32,best:f32)->f32 {
    let ds=d*(2.*r*mu+d);
    return local+ds/(sqrt(r*r+ds)+r)+best*slope*d-.001;
}
// A positive solar elevation and latitude above 86 degrees keep the entire
// 0.12 radian search inside the full-weight polar cap.
fn polarCast(n:vec3f,mu:f32)->f32 {
    let cap=select(-1,1,n.z>=0.);
    let local=sampleGrid(polarPosition(n),cap);
    let origin=scene.settings.x+local;
    let slope=scene.view.w*sqrt(max(0.,1.-mu*mu));
    if slope<1e-7 {return 0.;}
    let pitch=scene.bounds.y;
    let lower=mu-slope;
    let reach=min(.12*origin,sqrt(origin*origin*lower*lower+2.*origin*max(0.,scene.camera.w-local))-origin*lower+pitch);
    var p=polarPosition(n+scene.sun.xyz*(pitch/origin));
    var deepest=max(-1.,marginAt(p,cap,pitch,origin,mu,local,slope));
    let chunk=8.*pitch;
    for(var d=pitch;d<reach;d+=chunk) {
        let span=min(chunk,reach-d);
        let end=polarPosition(n+scene.sun.xyz*((d+span)/origin));
        if !compressedHeights || chordCeiling(p,end,vec2i(0),cap)>=rayFloor(d,local,origin,mu,slope,deepest) {
            deepest=max(deepest,traceChord(p,end,cap,d,span,origin,mu,local,slope));
        }
        if deepest>=1. {return 1.;}
        p=end;
    }
    if deepest<=-1. {return 0.;}
    return .5+(asin(deepest)+deepest*sqrt(1.-deepest*deepest))/pi;
}
// Through the 75–79 degree transition both grids contribute. The crests of
// the two bilinear fields can occur at different points along the same ray.
// Track their four grid coordinates together, keeping the small angles
// relative to the pole instead of subtracting nearly equal latitudes.
fn blendPosition(v:vec3f)->vec4f {
    let q=vec2f(pa(v.y,v.x),pa(length(v.xy),abs(v.z)));
    let base=q*(scene.shape.zw/vec2f(2.*pi,pi))-.5;
    let scale=(2.*scene.settings.y/scene.bounds.y)/(length(v)+abs(v.z));
    return vec4f(base,scale*vec2f(v.y,v.x*sign(v.z))-.5);
}
// Form a displacement before projecting. At the first ray sample a direct
// subtraction of projected positions can lose much of a metre-scale height
// difference, enough to switch the quarter-pixel refinement decision.
fn blendDelta(v:vec3f,t:f32,mu:f32)->vec4f {
    let o=scene.sun.xyz*t;
    let h=length(v.xy);
    let dh=(2.*dot(v.xy,o.xy)+dot(o.xy,o.xy))/(h+length(v.xy+o.xy));
    let dy=pa(h*o.z-v.z*dh,1.+v.z*o.z+h*dh);
    let dx=pa(v.x*o.y-v.y*o.x,h*h+dot(v.xy,o.xy));
    let base=vec2f(dx,-dy*sign(v.z))*(scene.shape.zw/vec2f(2.*pi,pi));
    let q=length(v)+abs(v.z);
    let dq=t*(2.*mu+t)/(length(v)+length(v+o))+sign(v.z)*o.z;
    let scale=(2.*scene.settings.y/scene.bounds.y)/(q+dq);
    let cap=scale*(o.yx-v.yx*(dq/q))*vec2f(1.,sign(v.z));
    return vec4f(base,cap);
}
fn relativeGrid(pos:vec2f,centre:vec2i,cap:i32,datum:f32)->f32 {
    let p=vec2i(floor(pos))+centre;
    let f=fract(pos);
    let posts=round(vec4f(node(p,cap),node(p+vec2i(1,0),cap),node(p+vec2i(0,1),cap),node(p+vec2i(1),cap))*2000.)-datum;
    return mix(mix(posts.x,posts.y,f.x),mix(posts.z,posts.w,f.x),f.y)*.0005;
}
fn blendHeight(p:vec4f,anchor:vec4i,cap:i32,datum:f32)->f32 {
    let w=1.-smoothstep(11.,15.,(f32(anchor.y)+p.y+.5)*(180./scene.shape.w));
    var h=0.;
    if w<1. {
        let q=vec2f(p.x,select(-1.-p.y,p.y,cap>0));
        let base=vec2i(i32(scene.shape.z)/2+anchor.x,select(i32(scene.shape.w)-anchor.y,anchor.y,cap>0));
        h=relativeGrid(q,base,0,datum);
    }
    if w>0. {
        let c=relativeGrid(p.zw,vec2i(i32(scene.bounds.x)/2)+anchor.zw,cap,datum);
        h=mix(h,c,w);
    }
    return h;
}
// The block minimum plus the largest possible residual bounds every
// decoded post. Bilinear interpolation and the cap blend cannot exceed
// their largest input. Keep all crossings at seams or large spans.
fn blockCeiling(block:vec2i,columns:i32,cap:i32)->f32 {
    let descriptor=terrainWord(2u*u32(block.y*columns+block.x)+1u,cap);
    return f32((descriptor&65535u)+(1u<<(descriptor>>16u))-1u)*.0005;
}
fn chordCeiling(start:vec2f,end:vec2f,centre:vec2i,cap:i32)->f32 {
    let size=select(vec2i(scene.shape.zw),vec2i(i32(scene.bounds.x)),cap!=0);
    let first=vec2i(floor(min(start,end)-.001))+centre;
    let last=vec2i(floor(max(start,end)+.001))+centre+1;
    if any(first<vec2i(0)) || any(last>=size) {return 1e6;}
    let lo=first/8;
    let hi=last/8;
    if any(hi>lo+1) {return 1e6;}
    let cols=size.x/8;
    let a=max(blockCeiling(lo,cols,cap),blockCeiling(vec2i(hi.x,lo.y),cols,cap));
    let b=max(blockCeiling(hi,cols,cap),blockCeiling(vec2i(lo.x,hi.y),cols,cap));
    return max(a,b);
}
fn blendCast(n:vec3f,mu:f32)->f32 {
    let cap=select(-1,1,n.z>=0.);
    let projected=blendPosition(n);
    let anchor=vec4i(floor(projected));
    let initial=fract(projected);
    let datum=round(node(anchor.zw+vec2i(i32(scene.bounds.x)/2),cap)*2000.);
    let offset=blendHeight(initial,anchor,cap,datum);
    let local=offset+datum*.0005;
    let origin=scene.settings.x+local;
    let cosine=sqrt(max(0.,1.-mu*mu));
    let slope=scene.view.w*cosine;
    if slope<1e-7 {return 0.;}
    let pitch=scene.bounds.y;
    let lower=mu-slope;
    let reach=min(.12*origin,sqrt(origin*origin*lower*lower+2.*origin*max(0.,scene.camera.w-local))-origin*lower+pitch);
    let parallel=length(n.xy);
    let east=vec3f(-n.y,n.x,0.)/parallel;
    let toward=(scene.sun.xyz-n*mu)/cosine;
    let cell=scene.settings.y*2.*pi/scene.shape.z;
    let columns=cell*parallel/max(.001,abs(dot(toward,east)));
    let rows=cell/max(.001,abs(dot(toward,cross(n,east))));
    let floorKm=max(.03,max(scene.crop.z,scene.crop.w)*.5*scene.settings.x);
    let step=select(min(pitch,min(columns,rows)),pitch,abs(n.z)>=sin(radians(79.)));
    let arc=clamp(step/scene.settings.x,min(floorKm/scene.settings.x,scene.camera.z),scene.camera.z);
    // Some Vulkan drivers lose several per mille of sin(arc) near 0.00006.
    // Use tan(arc)'s small-angle expansion over the lunar step range.
    let tangent=arc*(1.+arc*arc/3.);
    let first=origin*tangent/max(.0001,cosine-mu*tangent);
    var start=initial+blendDelta(n,first/origin,mu);
    var deepest=-1.;
    let chunk=4.*min(pitch,cell*.18);
    for(var d=first;d<reach;d+=chunk) {
        let span=min(chunk,reach-d);
        let end=initial+blendDelta(n,(d+span)/origin,mu);
        if compressedHeights {
            let bound=rayFloor(d,local,origin,mu,slope,deepest);
            let polar=vec2i(i32(scene.bounds.x)/2)+anchor.zw;
            let base=vec2i(i32(scene.shape.z)/2+anchor.x,select(i32(scene.shape.w)-anchor.y,anchor.y,cap>0));
            let a=vec2f(start.x,select(-1.-start.y,start.y,cap>0));
            let b=vec2f(end.x,select(-1.-end.y,end.y,cap>0));
            if chordCeiling(start.zw,end.zw,polar,cap)<bound && chordCeiling(a,b,base,0)<bound {
                start=end;
                continue;
            }
        }
        let delta=end-start;
        let speed=max(abs(delta),vec4f(1e-8));
        var next=select(fract(start),vec4f(1.)-fract(start),delta>vec4f(0.))/speed;
        next=select(next,vec4f(2.),abs(delta)<vec4f(1e-8));
        // A ray entering the fully polar field can pass many unused
        // meridians. Only trace the graticule while it carries weight.
        if f32(anchor.y)+max(start.y,end.y)+.5<11.*scene.shape.w/180. {
            next.x=2.; next.y=2.;
        }
        var at=0.;
        for(var i=0;i<32;i++) {
            let distance=d+span*at;
            let ds=distance*(2.*origin*mu+distance);
            let rise=ds/(sqrt(origin*origin+ds)+origin);
            let h=blendHeight(start+at*delta,anchor,cap,datum);
            let margin=(h-offset-rise)/(distance*slope);
            if margin>=1. {return 1.;}
            deepest=max(deepest,margin);
            if at>=1. {break;}
            at=min(1.,min(min(next.x,next.y),min(next.z,next.w)));
            next=select(next,next+1./speed,next<=vec4f(at));
        }
        start=end;
    }
    if deepest<=-1. {return 0.;}
    return .5+(asin(deepest)+deepest*sqrt(1.-deepest*deepest))/pi;
}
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
    let blend=capWeight(ll.y);
    let axis=vec3f(-sin(ll.x),cos(ll.x),0.);
    var east=0.;
    var north=0.;
    if blend<1. {
        east=(surface(ll+dx)-surface(ll-dx))/(cell*max(.05,cos(ll.y)));
        north=(surface(ll+dy)-surface(ll-dy))/cell;
    }
    if blend>0. {
        // Rotate the surface direction instead of adding a tiny increment
        // to a latitude close to pi/2. Keep the CPU sampler's ground spans.
        let pitch=scene.bounds.y;
        let parallel=length(n.xy);
        let rho=2.*radius*parallel/(length(n)+abs(n.z));
        let dl=min(pitch/max(1e-10,rho),pi/60.);
        let da=pitch/radius;
        let cap=select(-1,1,n.z>=0.);
        let centre=vec3f(n.xy*cos(dl),n.z);
        let side=vec3f(-n.y,n.x,0.)*sin(dl);
        let upper=n*cos(da);
        let vertical=cross(n,axis)*sin(da);
        let e=sampleGrid(polarPosition(centre+side),cap)-sampleGrid(polarPosition(centre-side),cap);
        let h=sampleGrid(polarPosition(upper+vertical),cap)-sampleGrid(polarPosition(upper-vertical),cap);
        east=mix(east,e/(2.*max(pitch,radius*parallel*dl)),blend);
        north=mix(north,h/(2.*pitch),blend);
    }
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
    let limb=saturate((1.-sqrt(r2))/(pixel*footprint)+.5);
    let twilight=mu>scene.bounds.z && mu<2.*solar;
    var local=0.;
    var light=1.;
    if twilight {
        let t=mu/sqrt(1.-mu*mu);
        let upper=(t+solar)/(1.-t*solar);
        if upper<0. && scene.settings.x+height(n)<scene.settings.x*sqrt(1.+upper*upper) {return limb;}
        local=localIncidence(n);
        if mu<=0. && local<=0. {return limb;}
    } else if mu>0. {
        let emission=dot(n,scene.view.xyz)-1./scene.camera.x;
        if mu*max(emission,sqrt(pixel))<=6.*(scene.crop.z+scene.crop.w) {
            let dx=vec2f(scene.crop.z*.5,0.);
            let dy=vec2f(0.,scene.crop.w*.5);
            let edge=abs(incidenceAt(p+dx,mu)-incidenceAt(p-dx,mu))+abs(incidenceAt(p+dy,mu)-incidenceAt(p-dy,mu));
            if edge>1e-7 {light=smoothstep(0.,3.*edge,mu);}
        }
    } else {return limb;}

    // Share the horizon search between day and twilight to keep a single
    // copy of the terrain sampler in the compiled ray marcher.
    let polar=!twilight && hasCaps() && scene.settings.w>0.;
    var shadow:f32;
    if polar && abs(n.z)>sin(radians(86.)) {
        shadow=polarCast(n,mu);
    } else if !floatOverview && polar && abs(n.z)>sin(radians(75.)) {
        shadow=blendCast(n,mu);
    } else {
        shadow=occlusion(n,mu,twilight);
    }
    if twilight {
        let shade=1.-(1.-shadow)*saturate(local*5.);
        return mix(shade,shadow,smoothstep(0.,2.*solar,mu))*limb;
    }
    return (1.-light*(1.-shadow))*limb;
}
fn reflectance(mu:f32,emission:f32)->f32 {
    let light=max(0.,mu);
    return 1.55*light/(light+max(.025,emission))+.225*light;
}
@compute @workgroup_size(8,8)
fn slopes(@builtin(global_invocation_id) id:vec3u) {
    if any(id.xy>=vec2u(scene.shape.xy)) {return;}
    let i=id.x+id.y*u32(scene.shape.x);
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
    atomicStore(&mask[i],bitcast<u32>(gain));
}
