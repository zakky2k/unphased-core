// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
// Same scene layout and BGR channel convention as the lunar photo sampler.
struct Scene {
    observer:vec4f, right:vec4f, up:vec4f, sun:vec4f,
    crop:vec4f, camera:vec4f, shape:vec4f, layers:vec4f,
    passthrough:vec4f, weights:vec4f, detailBand:vec4f, control:vec4f,
}
struct Layer { rgba:vec4f, low:f32 }
@group(0) @binding(0) var<uniform> sc:Scene;
@group(0) @binding(1) var<storage,read> maps:array<vec4f>;
@group(0) @binding(2) var<storage,read> lookup:array<u32>;
@group(0) @binding(3) var<storage,read> slots:array<u32>;
@group(0) @binding(4) var<storage,read> tiles:array<u32>;
@group(0) @binding(5) var<storage,read_write> requests:array<atomic<u32>>;
@group(0) @binding(6) var<storage,read_write> outputPixels:array<u32>;
const light=vec3f(.0722,.7152,.2126);
fn discover()->bool {return sc.control.x!=0.;}
// Four bilinear taps and their low-pass neighbours usually share a page.
// A per-invocation cache avoids contending on the same global request bit.
var<private> lastPage:u32=0xffffffffu;
fn post(p:vec2i,g:vec4i)->u32 {
    let tile=p/g.z;
    let page=u32(g.w+tile.y*((g.x+g.z-1)/g.z)+tile.x);
    if discover() {
        if page!=lastPage {
            atomicOr(&requests[page>>5u],1u<<(page&31u));
            lastPage=page;
        }
        return 0u;
    }
    let slot=slots[page];
    if slot==0u {return 0u;}
    let q=vec2u(p%g.z);
    return tiles[(slot-1u)*262144u+q.y*512u+q.x];
}
fn channels(v:u32)->vec3f {
    return vec3f(vec3u(v,v>>8u,v>>16u)&vec3u(255));
}
fn base(source:u32,uv:vec2f)->vec3f {
    let g=vec4i(maps[source*5u]);
    var pos=uv*vec2f(g.xy)-.5;
    pos.y=clamp(pos.y,0.,f32(g.y-1));
    let p=vec2i(floor(pos));
    let f=fract(pos);
    let x=(p.x+g.x)%g.x;
    let r=(p.x+1)%g.x;
    let y=min(p.y+1,g.y-1);
    let tl=channels(post(vec2i(x,p.y),g));
    let tr=channels(post(vec2i(r,p.y),g));
    let bl=channels(post(vec2i(x,y),g));
    let br=channels(post(vec2i(r,y),g));
    return mix(mix(tl,tr,f.x),mix(bl,br,f.x),f.y);
}
fn readOverlay(g:vec4i,gains:vec3f,pos:vec2f)->vec4f {
    let p=vec2i(floor(pos-.5));
    let f=fract(pos-.5);
    var total=vec4f(0.);
    for(var j=0;j<2;j++) {
        for(var i=0;i<2;i++) {
            let at=p+vec2i(i,j);
            if any(at<vec2i(0)) || any(at>=g.xy) {continue;}
            let w=select(1.-f.x,f.x,i!=0)*select(1.-f.y,f.y,j!=0);
            if w<=0. {continue;}
            let v=post(at,g);
            if (v>>24u)>=128u {total+=w*vec4f(channels(v),1.);}
        }
    }
    if total.a<=0. {return vec4f(0.);}
    return vec4f(clamp(total.rgb/total.a*gains,vec3f(0.),vec3f(255.)),saturate(total.a));
}
fn overlay(source:u32,ll:vec2f,radius:f32)->Layer {
    if source==0u {return Layer();}
    let k=source*5u;
    let grid=vec4i(maps[k]);
    let geo=maps[k+1u];
    let opt=maps[k+2u];
    let gain=maps[k+3u];
    var pos:vec2f;
    var spread:f32;
    var weight=1.;
    if opt.x==1. {
        var delta=ll.x-geo.x;
        delta-=360.*round(delta/360.);
        pos=vec2f(delta,geo.y-ll.y)*geo.z+.5;
        let size=vec2f(grid.xy)*geo.w;
        if any(pos<vec2f(-.5)) || any(pos>size+.5) {return Layer();}
        if opt.y==2. {
            let edge=min(pos,size-pos);
            weight=smoothstep(0.,.02*geo.z,min(edge.x,edge.y));
        }
        pos/=geo.w;
        if opt.y==1. {pos=clamp(pos,vec2f(.5),vec2f(grid.xy)-.5);}
        spread=radius*geo.z/geo.w;
    } else {
        let lat=ll.y*geo.w;
        if lat<max(opt.z,gain.w) {return Layer();}
        let rho=2.*sc.layers.w*tan(radians((90.-lat)*.5))/geo.z;
        let plane=rho*vec2f(sin(radians(ll.x)),cos(radians(ll.x))*geo.w);
        let m=maps[k+4u];
        pos=geo.xy+vec2f(dot(m.xy,plane),dot(m.zw,plane));
        if opt.y!=1. {weight=smoothstep(opt.z,opt.w,lat);}
        spread=radians(radius)*sc.layers.w/geo.z;
    }
    if weight<=0. {return Layer();}
    var result=Layer(readOverlay(grid,gain.rgb,pos),0.);
    result.rgba.a*=weight;
    if spread>0. && (discover() || result.rgba.a>0.) {
        let stepSize=vec2f(max(1.5,spread),0.);
        let centre=dot(result.rgba.rgb,light);
        var delta=0.;
        for(var i=0;i<4;i++) {
            let offset=select(stepSize,stepSize.yx,i>=2);
            let tap=readOverlay(grid,gain.rgb,pos+select(-offset,offset,i%2==1));
            delta+=tap.a*(dot(tap.rgb,light)-centre);
        }
        result.low=centre+.125*delta;
    }
    return result;
}
fn hasWac(s:i32)->bool {return lookup[256+2*s]+lookup[257+2*s]!=0u;}
fn sector(s:i32,ll:vec2f,r:f32)->Layer {
    let layer=overlay(lookup[256+2*s],ll,r);
    if layer.rgba.a>0. {return layer;}
    return overlay(lookup[257+2*s],ll,r);
}
fn wac(ll:vec2f,r:f32)->Layer {
    let east=select(ll.x,ll.x+360.,ll.x<0.);
    let lat=abs(ll.y);
    let q=min(3,i32(east/90.));
    let h=select(0,5,ll.y<0.);
    var a=sector(h+select(q,4,lat>=60.),ll,r);
    if !discover() && a.rgba.a<=0. {return a;}
    var edge=.08;
    if lat>=60. {
        if !hasWac(h+q) {edge=min(edge,lat-60.);}
    } else {
        let lon=east-f32(q*90);
        if !hasWac(h+(q+3)%4) {edge=min(edge,lon);}
        if !hasWac(h+(q+1)%4) {edge=min(edge,90.-lon);}
        if !hasWac(5-h+q) {edge=min(edge,lat);}
        if lat>60.-.08 {
            let cap=sector(h+4,vec2f(ll.x,select(60.001,-60.001,h!=0)),0.).rgba.a;
            if cap<1. {edge=min(edge,60.-lat+.08*cap);}
        }
    }
    a.rgba.a*=smoothstep(0.,.08,edge);
    return a;
}
fn kaguya(cell:vec2i)->u32 {
    if cell.y<0 || cell.y>=60 {return 0u;}
    let x=(cell.x+120)%120;
    if sc.layers.y!=0. && x>=51 && x<55 && cell.y>=25 && cell.y<29 {return u32(sc.layers.y);}
    return lookup[x+256*(cell.y+2)];
}
fn regional(ll:vec2f,r:f32)->Layer {
    if sc.shape.w==0. {return overlay(u32(sc.layers.y),ll,r);}
    let coord=vec2f(select(ll.x,ll.x-360.,ll.x>=180.)+180.,90.-ll.y);
    let cell=vec2i(floor(coord/3.));
    var a=overlay(kaguya(cell),ll,r);
    let delta=coord-vec2f(cell*3);
    var edge=.02;
    if delta.x<edge && kaguya(cell-vec2i(1,0))==0u {edge=delta.x;}
    if 3.-delta.x<edge && kaguya(cell+vec2i(1,0))==0u {edge=3.-delta.x;}
    if delta.y<edge && kaguya(cell-vec2i(0,1))==0u {edge=delta.y;}
    if 3.-delta.y<edge && kaguya(cell+vec2i(0,1))==0u {edge=3.-delta.y;}
    a.rgba.a*=smoothstep(0.,.02,edge);
    return a;
}
fn linear(c:vec3f)->vec3f {
    let s=c/255.;
    return select(pow((s+.055)/1.055,vec3f(2.4)),s/12.92,s<=vec3f(.04045));
}
fn combine(bg:vec3f,a:vec4f)->vec3f {
    if a.a<=0. {return bg;}
    if a.a>=1. {return a.rgb;}
    let v=mix(linear(bg),linear(a.rgb),a.a);
    return 255.*saturate(select(1.055*pow(v,vec3f(1./2.4))-.055,12.92*v,v<=vec3f(.0031308)));
}
fn tone(c:vec3f,row:u32)->vec3f {
    let i=vec3u(clamp(c,vec3f(0.),vec3f(255.)))+vec3u(row*256u);
    return vec3f(vec3u(lookup[i.x],lookup[i.y],lookup[i.z]));
}
fn over(a:Layer,b:Layer)->Layer {
    let under=(1.-a.rgba.a)*b.rgba.a;
    if under<=0. {return a;}
    if a.rgba.a<=0. {return b;}
    let sum=a.rgba.a+under;
    let f=under/sum;
    return Layer(vec4f(mix(a.rgba.rgb,b.rgba.rgb,f),sum),mix(a.low,b.low,f));
}
fn tap(x:i32,y:i32)->vec4f {
    let v=lookup[x+256*(63+y)];
    let offset=vec2i(i32(v<<16u)>>16u,i32(v)>>16u);
    let valid=select(vec2f(0.),vec2f(1.),offset!=vec2i(-32768));
    return vec4f(vec2f(offset)*valid/8.,valid);
}
fn calibration(uv:vec2f)->vec4f {
    if sc.detailBand.w==0. {return vec4f(0.,0.,1.,0.);}
    var pos=uv*vec2f(120.,60.)-.5;
    pos.y=clamp(pos.y,0.,59.);
    let p=vec2i(floor(pos));
    let f=fract(pos);
    let x=(p.x+120)%120;
    let r=(p.x+1)%120;
    let y=min(p.y+1,59);
    let sum=mix(mix(tap(x,p.y),tap(r,p.y),f.x),mix(tap(x,y),tap(r,y),f.x),f.y);
    return vec4f(sum.xy/max(sum.zw,vec2f(1e-6)),sum.zw);
}
// Keep in step with the CPU photo blend. Preserve low-frequency brightness and gamut.
fn blend(nasa:vec3f,low:f32,broad:vec3f,a:Layer,b:Layer,cal:vec4f)->vec3f {
    let w=sc.weights.x*a.rgba.a;
    let k=sc.weights.y*b.rgba.a;
    let detailWeight=(sc.detailBand.x+sc.weights.z)*b.rgba.a;
    if max(max(w,k),detailWeight)<=0. {return nasa;}
    let n=dot(nasa,light);
    let v=dot(a.rgba.rgb,light);
    let upper=low+w*cal.z*(1.-sc.passthrough.z)*(a.low+cal.x-low);
    let residual=dot(b.rgba.rgb,light)-b.low;
    let fine=mix(clamp(residual,-19.,19.),residual,sc.detailBand.x);
    let detail=mix(mix(n-low,v-a.low,w),fine,detailWeight);
    let dark=1.-b.low/255.;
    let incoming=b.low+mix(70.*dark*dark,cal.y,cal.w);
    let brightness=clamp(mix(upper,incoming,k)+detail,0.,255.);
    let inherited=mix(nasa-n,broad-dot(broad,light),k);
    let chroma=mix(mix(nasa-n,a.rgba.rgb-v,w)*(1.-k),inherited,sc.passthrough.y);
    let high=max(1e-6,max(chroma.x,max(chroma.y,chroma.z)));
    let bottom=max(1e-6,-min(chroma.x,min(chroma.y,chroma.z)));
    return brightness+min(1.,min((255.-brightness)/high,brightness/bottom))*chroma;
}
fn overview(uv:vec2f)->f32 {
    return dot(tone(base(1u,vec2f(fract(uv.x),uv.y)),62u),light);
}
fn lowLight(uv:vec2f,nasa:vec3f)->f32 {
    let s=max(sc.passthrough.w/360.,sc.detailBand.z);
    var centre=dot(nasa,light);
    if sc.layers.x!=0. {centre=overview(uv);}
    var sum=0.;
    for(var i=0;i<4;i++) {
        let offset=select(vec2f(s,0.),vec2f(0.,2.*s),i>=2);
        sum+=overview(uv+select(-offset,offset,i%2==1));
    }
    return .5*centre+.125*sum;
}
fn colour(uv:vec2f,ll:vec2f)->vec3f {
    let blending=sc.passthrough.x!=0.;
    let isK=blending && sc.weights.w!=0.;
    let needK=isK && (sc.detailBand.x>0. || sc.weights.z>0.);
    let needLow=blending && (sc.weights.x>0. || needK);
    let r=select(0.,sc.passthrough.w,needLow);
    var a:Layer;
    var b:Layer;
    if !blending || select(sc.weights.x>0.,needK,isK) {
        let layer=regional(ll,select(r,sc.passthrough.w,isK));
        if isK {b=layer;} else {a=layer;}
    }
    var broad:vec3f;
    if sc.detailBand.y!=0. && (discover() || b.rgba.a>0.) {
        broad=tone(base(u32(sc.detailBand.y),uv),62u);
    }
    if blending && sc.weights.y>=1. && b.rgba.a>=1. {
        return blend(vec3f(0.),0.,broad,a,b,calibration(uv));
    }
    if select(a.rgba.a<=0.,sc.weights.x>0. && a.rgba.a<1.,blending) {a=over(a,wac(ll,r));}
    if select(a.rgba.a<=0.,sc.weights.x>0. && a.rgba.a<1.,blending) {
        a=over(a,overlay(u32(sc.layers.z),ll,r));
    }
    if !blending && a.rgba.a>=1. {return a.rgba.rgb;}
    var nasa=base(max(1u,u32(sc.layers.x)),uv);
    if !blending {return combine(nasa,a.rgba);}
    nasa=tone(nasa,62u);
    var low=dot(nasa,light);
    if needLow && (discover() || max(a.rgba.a,b.rgba.a)>0.) {low=lowLight(uv,nasa);}
    return blend(nasa,low,broad,a,b,calibration(uv));
}
fn pixel(id:vec2u)->u32 {
    let p=sc.crop.xy+(vec2f(id)+.5)*sc.crop.zw;
    let r2=dot(p,p);
    if r2>1. || abs(p.y)>=1. {return 0u;}
    let s=r2*sc.camera.y*sc.camera.y;
    let z=(sc.camera.x*s+sqrt(1.-r2))/(1.+s);
    let n=sc.observer.xyz*z+(sc.right.xyz*p.x-sc.up.xyz*p.y)*((sc.camera.x-z)*sc.camera.y);
    let nz=clamp(n.z,-1.,1.);
    let ll=vec2f(pa(n.y,n.x),pa(nz,sqrt(max(0.,1.-nz*nz))));
    let uv=.5+ll/vec2f(2.*pi,-pi);
    let floorLight=sc.shape.z;
    let full=select(.0093,min(0.,floorLight+.0093),floorLight<0.);
    let day=select(smoothstep(floorLight,full,dot(n,sc.sun.xyz)),1.,sc.camera.z==0.);
    let alpha=u32(clamp((1.-sqrt(r2))/max(sc.crop.z,sc.crop.w)*255.+128.,0.,255.));
    let opacity=f32(alpha)/255.;
    var c:vec3u;
    if day>0. {c=vec3u(tone(colour(uv,degrees(ll)),0u)*opacity);}
    if day<1. {
        var bg=base(1u,uv);
        if sc.passthrough.x!=0. {bg=tone(bg,62u);}
        let back=vec3u(tone(bg,0u)*opacity);
        c=vec3u(round(mix(vec3f(back),vec3f(c),day)));
    }
    if sc.camera.w!=0. {c=vec3u(0u,0u,u32(.7*dot(vec3f(c),light)));}
    return (alpha<<24u)|(c.z<<16u)|(c.y<<8u)|c.x;
}
@compute @workgroup_size(8,8)
fn photo(@builtin(global_invocation_id) id:vec3u) {
    if any(id.xy>=vec2u(sc.shape.xy)) {return;}
    let value=pixel(id.xy);
    if !discover() {outputPixels[id.y*u32(sc.shape.x)+id.x]=value;}
}
