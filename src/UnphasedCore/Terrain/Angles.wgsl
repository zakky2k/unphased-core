// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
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
