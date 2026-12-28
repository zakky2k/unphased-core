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
    return sampleGrid(samplePosition(p));
}

fn sampleGrid(uv:vec2f)->f32 {
    if uv.y< -.5 || uv.y>scene.shape.w-.5 || (scene.up.w==0. && (uv.x< -.5 || uv.x>scene.shape.z-.5)) {return missing;}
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
    if scene.settings.w>0. {
        let scale=dot(point,point)*scene.camera.y*scene.camera.y;
        let axial=(scene.camera.x*scale+sqrt(1.-dot(point,point)))/(1.+scale);
        let lateral=(scene.right.xyz*point.x-scene.up.xyz*point.y)*((scene.camera.x-axial)*scene.camera.y);
        return planetaryCast(n,mu,lateral+scene.view.xyz*(axial-1.));
    }
    return occlusion(n,mu,true);
}

// Traverse bilinear cells along short chords in projected grid space.
// Include cell boundaries where a narrow ridge can be lost to fixed-pitch sampling.
fn samplePosition(p:vec3f)->vec2f {
    let b=scene.bounds;
    let lon=degrees(pa(p.y,p.x));
    let lat=degrees(pa(p.z,length(p.xy)));
    var dx=lon-b.x;
    if dx<0. {dx+=360.;}
    return vec2f(dx,b.w-lat)*scene.shape.zw/(b.zw-b.xy)-.5;
}
fn chordHeight(p:vec2f,cap:i32)->f32 {return sampleGrid(p);}
// The camera-relative offset retains sub-cell precision on narrow regional grids.
fn projected(offset:vec3f)->vec2f {
    let v=scene.view.xyz;
    let h=length(v.xy);
    let dh=(2.*dot(v.xy,offset.xy)+dot(offset.xy,offset.xy))/max(1e-10,h+length(v.xy+offset.xy));
    let dy=pa(h*offset.z-v.z*dh,1.+v.z*offset.z+h*dh);
    var dx=pa(v.x*offset.y-v.y*offset.x,h*h+dot(v.xy,offset.xy));
    if h<.00001 {dx=pa(v.y+offset.y,v.x+offset.x)-pa(v.y,v.x);}
    var q=scene.bounds.xy+vec2f(dx,-dy)*scene.bounds.zw;
    let full=2.*pi*scene.bounds.z;
    // Put the regional longitude discontinuity opposite the patch, so a ray
    // exiting through the west never sweeps across the entire grid in one step.
    let gap=select(.5*(full-scene.shape.z),0.,scene.up.w!=0.);
    q.x-=floor((q.x+gap)/full)*full;
    return q-.5;
}
fn blockPeak(q:vec2u)->f32 {
    let shape=vec2u(scene.shape.zw);
    return bitcast<f32>(dem[shape.x*shape.y+q.y*((shape.x+15u)/16u)+q.x]);
}
fn belowRay(p:vec2f,end:vec2f,lower:f32)->bool {
    let last=vec2u(scene.shape.zw)-1u;
    let lo=min(vec2u(max(vec2f(0.),min(p,end))),last)/16u;
    let hi=min(vec2u(max(vec2f(0.),max(p,end)))+1u,last)/16u;
    if any(hi>lo+1u) {return false;}
    var peak=blockPeak(lo);
    if lo.x!=hi.x {peak=max(peak,blockPeak(vec2u(hi.x,lo.y)));}
    if lo.y!=hi.y {
        peak=max(peak,blockPeak(vec2u(lo.x,hi.y)));
        peak=max(peak,blockPeak(hi));
    }
    return peak<lower;
}
fn planetaryCast(n:vec3f, mu:f32,offset:vec3f)->f32 {
    let start=projected(offset);
    let local=sampleGrid(start);
    if local==missing {return 0.;}
    let radius=scene.settings.x;
    let origin=radius+local;
    let cosine=sqrt(max(0.,1.-mu*mu));
    let slope=scene.view.w*cosine;
    let pitch=scene.camera.z*radius;
    let lower=mu-slope;
    let reach=min(.15*radius,sqrt(origin*origin*lower*lower+2.*origin*max(0.,scene.camera.w-local))-origin*lower+pitch);
    var first=pitch;
    let east=vec3f(-n.y,n.x,0.)/max(.001,length(n.xy));
    let toward=(scene.sun.xyz-n*mu)/cosine;
    let cell=radius*2.*pi/scene.shape.z;
    let columns=cell*length(n.xy)/max(.001,abs(dot(toward,east)));
    let rows=cell/max(.001,abs(dot(toward,cross(n,east))));
    let floorKm=max(.03,max(scene.crop.z,scene.crop.w)*.5*radius);
    if scene.up.w!=0. && floorKm<pitch {first=clamp(min(columns,rows),floorKm,pitch);}
    var p=projected(offset+scene.sun.xyz*(first/origin));
    var deepest=max(-1.,marginAt(p,0,first,origin,mu,local,slope));
    if deepest>=1. {return 1.;}
    let width=scene.shape.z;
    let wrap=scene.up.w!=0.;
    let chunk=clamp(0.0005*radius*length(n.xy),pitch*.5,8.*pitch);
    for(var d=first;d<reach;d+=chunk) {
        let span=min(chunk,reach-d);
        var end=projected(offset+scene.sun.xyz*((d+span)/origin));
        let raw=end;
        if abs(end.x-p.x)>width*.5 && wrap {end.x-=round((end.x-p.x)/width)*width;}
        if !wrap && ((end.x>width-.5 && p.x>width-.5) || (end.x< -.5 && p.x< -.5)) {break;}
        // At distance t the radial rise exceeds t*mu by
        // t²*(1-mu²)/(newRadius+origin+t*mu). Bound the denominator
        // from above for this whole chord and keep a metre of slack.
        // Only skip if no post can improve the strongest obstruction.
        let gradient=mu+deepest*slope;
        let curve=d*d*(1.-mu*mu)/ (2.*(origin+d+span));
        let bound=local+min(d*gradient,(d+span)*gradient)+curve-.001;
        let interior=min(p.x,end.x)>=0. && max(p.x,end.x)<width-1.;
        if (!wrap || interior) && belowRay(p,end,bound) {
            p=raw;
            continue;
        }
        // Coarse global cells span several kilometres. A maximum inside
        // the first few cells can sit between posts, where a small height
        // error still covers a large fraction of the apparent solar disc.
        if wrap && d<4.*pitch && span<=pitch {
            for(var i=1;i<4;i++) {
                let t=f32(i)*.25;
                deepest=max(deepest,marginAt(p+t*(end-p),0,d+t*span,origin,mu,local,slope));
            }
        }
        deepest=max(deepest,traceChord(p,end,0,d,span,origin,mu,local,slope));
        if deepest>=1. {return 1.;}
        p=raw;
    }
    if deepest<=-1. {return 0.;}
    return .5+(asin(deepest)+deepest*sqrt(1.-deepest*deepest))/pi;
}
