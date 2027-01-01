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
        if scene.settings.z>0. {
            return cellCast(n,mu,lateral+scene.view.xyz*(axial-1.));
        }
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
fn projectionDelta(offset:vec3f)->vec2f {
    let v=scene.view.xyz;
    let h=length(v.xy);
    let dh=(2.*dot(v.xy,offset.xy)+dot(offset.xy,offset.xy))/max(1e-10,h+length(v.xy+offset.xy));
    let dy=pa(h*offset.z-v.z*dh,1.+v.z*offset.z+h*dh);
    var dx=pa(v.x*offset.y-v.y*offset.x,h*h+dot(v.xy,offset.xy));
    if h<.00001 {dx=pa(v.y+offset.y,v.x+offset.x)-pa(v.y,v.x);}
    return vec2f(dx,-dy)*scene.bounds.zw;
}
fn projected(offset:vec3f)->vec2f {
    var q=scene.bounds.xy+projectionDelta(offset);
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

// Full-resolution planetary traversal. Distances along the great circle
// are radians. The two grid scales can differ, even on a global raster.
// Short rays can hit the next post within a fraction of a microradian.
// On some GPUs the native sine rounds this interval to zero. Preserve the
// small angle through the intersection, height and derivative calculations.
fn shortSin(x:f32)->f32 {
    if abs(x)>.25 {return sin(x);}
    let q=x*x;
    return x*(1.+q*(-1./6.+q*(1./120.-q/5040.)));
}
fn shortCos(x:f32)->f32 {
    if abs(x)>.25 {return cos(x);}
    let q=x*x;
    return 1.+q*(-.5+q*(1./24.+q*(-1./720.+q/40320.)));
}

fn rowCrossing(c:f32, z:f32, b:f32, delta:f32, side:f32)->f32 {
    // Solve z*cos(t) + b*sin(t) = sin(latitude - delta) with tan(t/2).
    // Choose the root on this side of the latitude reversal.
    let halfS=shortSin(.5*delta);
    let diff= -c*shortSin(delta)-2.*z*halfS*halfS;
    let disc=b*b-diff*(2.*z+diff);
    if disc<0. {return 4.;}
    let root=side*sqrt(disc);
    let direct=b*side<=0.;
    let den=select(2.*z+diff,b-root,direct);
    if den==0. {return 4.;}
    let u=select(b+root,diff,direct)/den;
    if u<=0. {return 4.;}
    return 2.*pa(u,1.);
}

fn gridDelta(c:f32,z:f32,heading:vec2f,t:f32)->vec2f {
    let a=shortCos(t);
    let d=shortSin(t)*heading;
    let radial=c*a-z*d.y;
    let rho=length(vec2f(radial,d.x));
    var dr=rho-radial;
    if radial>0. {dr=d.x*d.x/(rho+radial);}
    return vec2f(pa(d.x,radial),-pa(d.y-z*dr,a+c*dr))*scene.bounds.zw;
}

fn discShade(cut:f32)->f32 {
    let u=clamp(cut,-1.,1.);
    let side=sqrt(max(0.,1.-u*u));
    return clamp(.5+(pa(u,side)+u*side)/pi,0.,1.);
}

// Apparent elevation and its derivative sign on this one bilinear patch.
// Differentiate atan2(r*cos(t)-r0, r*sin(t)) with respect to the arc t.
// Keep the height difference separate from the planetary radius.
fn slopeAndSign(t:f32, axis:f32, nz:f32, heading:vec2f, corner:vec2f, h:vec4f, z:f32, rowSign:f32, receiverPatch:bool, radius:f32)->vec2f {
    let sn=shortSin(t);
    let cs=shortCos(t);
    let scale=scene.bounds.zw;
    // On either side of an exact pole crossing the meridian keeps its
    // column. Use the current row direction even at the singular point.
    var d=vec2f(0.,rowSign*t*scale.y);
    var velocity=vec2f(0.,rowSign*scale.y);
    if rowSign==0. {
        let rho=max(1e-18,length(vec2f(axis*cs-nz*heading.y*sn,heading.x*sn)));
        d=gridDelta(axis,nz,heading,t);
        velocity=scale*vec2f(axis*heading.x/rho,nz*sn-axis*heading.y*cs)/rho;
    }
    let uv=clamp(d-corner,vec2f(0.),vec2f(1.));
    let mixed=h.w-h.z-h.y+h.x;
    let gradient=h.yz-h.xx;
    let level=h.x+dot(gradient,uv)+mixed*uv.x*uv.y;
    var rise=level-z;
    if receiverPatch {
        rise=dot(d,gradient-mixed*corner.yx)+mixed*d.x*d.y;
    }
    let rate=dot(gradient+mixed*uv.yx,velocity);
    let halfS=shortSin(.5*t);
    let curvature=2.*halfS*halfS;
    return vec2f((rise/(radius+level)-curvature)/sn,
                 rate*sn-(radius+level)*(rise/(radius+z)+curvature));
}

fn cellCast(n:vec3f, mu:f32, offset:vec3f)->f32 {
    let grid=scene.shape.zw;
    let scale=scene.bounds.zw;
    let width=2.*pi*scale.x;
    let wrap=scene.up.w!=0.;
    let axis=length(n.xy);
    // Keep the receiver's fractional offset separate from an integral post.
    // A subpixel sample very close to a grid line can otherwise round onto
    // its opposite slope before even tracing the first ray.
    let residual=vec2f(scene.camera.z,scene.settings.w)-vec2f(1.);
    let delta=residual+projectionDelta(offset);
    var low=delta-round(delta);
    var start=scene.bounds.xy+round(delta);
    var east=vec2f(-n.y,n.x)/max(axis,1e-20);
    if axis<1e-12 {
        // At the pole the outgoing solar meridian defines the receiver.
        east=normalize(vec2f(-scene.sun.y,scene.sun.x));
        let lon=pa(scene.sun.y,scene.sun.x)-pa(scene.view.y,scene.view.x);
        start.x=scene.bounds.x+round(residual.x+lon*scale.x);
        low.x=residual.x+lon*scale.x-round(residual.x+lon*scale.x);
    }
    let gap=select(.5*(width-grid.x),0.,wrap);
    let shift=floor((start.x+low.x+.5+gap)/width)*width;
    start.x-=round(shift);
    low.x-=shift-round(shift);
    if start.y+low.y< -.5 || start.y+low.y>grid.y-.5 ||
       (!wrap && (start.x+low.x< -.5 || start.x+low.x>grid.x-.5)) {return 0.;}
    let base=vec2i(start)+vec2i(floor(low));
    let h0=vec4f(node(base.x,max(0,base.y)),node(base.x+1,max(0,base.y)),
                 node(base.x,max(0,base.y+1)),node(base.x+1,max(0,base.y+1)));
    if any(h0==vec4f(missing)) {return 0.;}
    let uv0=fract(low);
    // Subtract a nearby common height before interpolation. Subtracting
    // two kilometre-scale heights afterwards loses short chord rises.
    let datum=select(select(h0.x,h0.y,uv0.x>.5),select(h0.z,h0.w,uv0.x>.5),uv0.y>.5);
    let rel=h0-vec4f(datum);
    let z=mix(mix(rel.x,rel.y,uv0.x),mix(rel.z,rel.w,uv0.x),uv0.y);
    let radius=scene.settings.x+datum;
    let sunRadius=scene.view.w;
    let cosine=sqrt(max(0.,1.-mu*mu));
    let altitude=pa(mu,cosine);
    let lower=altitude-sunRadius;
    let room=max(0.,scene.camera.w-datum-z)/(scene.settings.x+scene.camera.w);
    let s=shortSin(.5*lower);
    let chord=clamp(s*s+.5*room*shortCos(lower),0.,1.);
    let stop=2.*pa(sqrt(chord),sqrt(1.-chord))-lower;
    if stop<=0. {return 0.;}
    let direction=(scene.sun.xyz-n*mu)/cosine;
    let heading=vec2f(dot(direction.xy,east),dot(direction,cross(n,vec3f(east,0.))));
    let meridian=abs(heading.x)<1e-7;
    let b=axis*heading.y;
    var turn=4.;
    if n.z*b>0. {turn=pa(abs(b),abs(n.z));}
    let north=scene.settings.y;
    let south=north+pi*scale.y;
    let sx=select(1,-1,!meridian && heading.x<0.);
    var sy=select(1,-1,b>0. || (b==0. && n.z<0.));
    var ij=base-select(vec2i(0),vec2i(1),(vec2i(sx,sy)<vec2i(0)) & (fract(low)==vec2f(0.)));
    var best=tan(lower);
    var a=0.;
    var entering=false;
    var sameOrigin=true;
    let divisions=u32(scene.settings.z);
    // Each iteration advances a cell boundary, the geographic seam or
    // the single latitude turn. Stop at the enclosing sphere or tile edge.
    loop {
        // Subtract post addresses as integers. Floating-point reassociation
        // can otherwise round the fractional offset back into a large index.
        let relative=ij-vec2i(start);
        let corner=vec2f(relative)-low;
        // After a seam or pole change the new patch can have a different
        // height at the virtual ray origin. Do not cancel its constant term.
        let receiverPatch=sameOrigin && all(corner<=vec2f(0.)) && all(corner>=vec2f(-1.));
        let side=select(vec2i(0),vec2i(1),vec2i(sx,sy)>vec2i(0));
        let edge=vec2f(ij+side);
        let distance=vec2f(relative+side)-low;
        // A global archive may overhang 360 degrees by a whole post.
        // Clip at the physical seam even when another stored column exists.
        let xLimit=select(grid.x,width,wrap)-.5;
        let endX=edge.x<0. || edge.x>=xLimit;
        let endY=(edge.y<0. && north< -.5) || (edge.y>=grid.y && south>grid.y-.5);
        let dx=abs(select(distance.x,clamp(edge.x,-.5,xLimit)-start.x-low.x,endX))/scale.x;
        let dy=select(distance.y,clamp(edge.y,-.5,grid.y-.5)-start.y-low.y,endY)/scale.y;
        var tx=4.;
        // A non-meridional ray cannot reach the opposite longitude before
        // half an orbit. Beyond it atan2 would return a past crossing.
        if !meridian && dx<pi {
            tx=pa(axis*shortSin(dx),abs(heading.x)*shortCos(dx)+heading.y*n.z*shortSin(dx));
        }
        var ty=4.;
        if endY || (edge.y>=north && edge.y<=south) {
            ty=select(rowCrossing(axis,n.z,b,dy,f32(sy)),abs(dy),meridian);
        }
        let end=max(a,min(min(tx,ty),min(turn,stop)));
        let top=max(0,ij.y);
        let bot=max(0,ij.y+1);
        let absolute=vec4f(node(ij.x,top),node(ij.x+1,top),node(ij.x,bot),node(ij.x+1,bot));
        // A missing patch cannot cast. Continue past it to test later crests.
        if all(absolute!=vec4f(missing)) {
            let h=absolute-vec4f(datum);
            let mixed=h.w-h.z-h.y+h.x;
            let grad=vec2f(h.y-h.x,h.z-h.x)-mixed*corner.yx;
            if a==0. {
                let xRate=select(heading.x/max(axis,1e-20),0.,meridian);
                best=max(best,dot(grad*scale,vec2f(xRate,-heading.y))/(radius+z));
            }
            let ceiling=max(max(h.x,h.y),max(h.z,h.w));
            let nearest=clamp(pa(-best,1.),a,end);
            let halfS=shortSin(.5*nearest);
            let required=2.*halfS*halfS+best*shortSin(nearest);
            if end>a && ceiling-z>=(radius+ceiling)*required-.00005 {
                for(var k=select(1u,0u,entering && a>0.);k<=divisions;k++) {
                    let t=a+(end-a)*f32(k)/f32(divisions);
                    var d=vec2f(0.,f32(sy)*t*scale.y);
                    if !meridian {d=gridDelta(axis,n.z,heading,t);}
                    var uv=clamp(d-corner,vec2f(0.),vec2f(1.));
                    if k==divisions {
                        if tx<=end && !endX {uv.x=select(0.,1.,sx>0);d.x=distance.x;}
                        if ty<=end && !endY {uv.y=select(0.,1.,sy>0);d.y=distance.y;}
                    }
                    let level=mix(mix(h.x,h.y,uv.x),mix(h.z,h.w,uv.x),uv.y);
                    var rise=level-z;
                    if receiverPatch {
                        rise=dot(d,grad)+mixed*d.x*d.y;
                    }
                    let halfSin=shortSin(.5*t);
                    best=max(best,(rise/(radius+level)-2.*halfSin*halfSin)/shortSin(t));
                }
                // Refine only a bracketed crest. The receiver tangent is
                // already included, so avoid the singular derivative at zero.
                if best<tan(altitude+sunRadius) {
                    let rowSign=select(0.,f32(sy),meridian);
                    var lo=select(end/1024.,a,a>0.);
                    var hi=end;
                    if slopeAndSign(lo,axis,n.z,heading,corner,h,z,rowSign,receiverPatch,radius).y>0. &&
                       slopeAndSign(hi,axis,n.z,heading,corner,h,z,rowSign,receiverPatch,radius).y<0. {
                        for(var step=0u;step<select(7u,9u,divisions==8u);step++) {
                            let mid=.5*(lo+hi);
                            let trial=slopeAndSign(mid,axis,n.z,heading,corner,h,z,rowSign,receiverPatch,radius);
                            best=max(best,trial.x);
                            if trial.y>0. {lo=mid;} else {hi=mid;}
                        }
                    }
                }
            }
        }
        let cut=(pa(best,1.)-altitude)/sunRadius;
        if cut>=1. {return 1.;}
        if end>=stop || (endY && ty<=end) || (!wrap && endX && tx<=end) {break;}
        a=end;
        entering=false;
        if tx<=end {
            ij.x+=sx;
            if endX {
                // Some global grids slightly overhang 360 degrees. Keep
                // the recorded pitch and evaluate both physical seam limits.
                let shifted=low.x-f32(sx)*width;
                start.x+=round(shifted);
                low.x=shifted-round(shifted);
                ij.x=select(i32(ceil(xLimit))-1,-1,sx>0);
                entering=true;
                sameOrigin=false;
            }
        }
        if ty<=end && ty<turn {ij.y+=sy;}
        if turn<=end {
            if meridian {
                start+=low;
                low=vec2f(0.);
                start.y=2.*select(south,north,n.z>0.)-start.y;
                start.x+=.5*width;
                if start.x>=width-.5 {start.x-=width;}
                if !wrap && start.x>grid.x-.5 {break;}
                ij.x=i32(floor(start.x));
                low=start-round(start);
                start=round(start);
                entering=true;
                sameOrigin=false;
            }
            sy= -sy;
            turn=4.;
        }
    }
    return discShade((pa(best,1.)-altitude)/sunRadius);
}
