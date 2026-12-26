// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
// Private dock adapter. The only resources are in-memory buffers supplied by the host.
const window=globalThis, location={hostname:'orrery.unphased.invalid'}, devicePixelRatio=1;
window.devicePixelRatio=1; window.addEventListener=addEventListener; const events={}, timers=new Map(), performance={now:()=>clockMs()};
let sequence=0, frame, message, resize;
window.chrome={webview:{
  addEventListener:(_,callback)=>message=callback,
  postMessage:data=>outbox(JSON.stringify(data))
}};
function send(json){message({data:JSON.parse(json)})}
function input(name,x,y,key){events[name]?.({pointerId:1,button:0,offsetX:x,offsetY:y,key,deltaY:y,preventDefault(){}})}
function addEventListener(){}
function requestAnimationFrame(fn){frame=fn;return 1}
function cancelAnimationFrame(){frame=null}
function setTimeout(fn,delay){timers.set(++sequence,[clockMs()+delay,fn]);return sequence}
function clearTimeout(id){timers.delete(id)}
class ResizeObserver{constructor(fn){resize=fn} observe(){}}
function tick(width,height){
  if(main.clientWidth!==width||main.clientHeight!==height){
    main.clientWidth=width;main.clientHeight=height;resize?.();
  }
  for(const [id,[at,fn]] of timers)if(clockMs()>=at){timers.delete(id);fn()}
  if(!frame)return false;
  const draw=frame;frame=null;draw(clockMs());main.flush();return true;
}
function buffer(key){
  const data=new Uint8Array(lengthOf(key));readBytes(key,data);return data.buffer;
}
const local={
  'states.bin':()=>({body:{pipeThrough:()=>buffer('states.bin')}}),
  'catalogue.json':()=>({json:()=>JSON.parse(catalogueText)}),
  'models.bin':()=>({arrayBuffer:()=>buffer('models.bin')})
};
function fetch(key){return {ok:true,...local[key]()}}
class Response{constructor(data){this.arrayBuffer=()=>data}}
class DecompressionStream{} // The host decompresses the byte planes before delivery.
class Blob{constructor([bytes]){this.bytes=bytes}}
const URL={createObjectURL:blob=>blob.bytes,revokeObjectURL(){}};
function atob(str){return decode64(str)}
function btoa(str){return encode64(str)}
class Image {
  id=++sequence;
  addEventListener(name,fn){this['on'+name]=fn}
  removeAttribute(){drop(this.id)}
  set src(value){
    const data=typeof value==='string'?new Uint8Array(buffer(value)):value;
    [this.naturalWidth,this.naturalHeight]=JSON.parse(decodeImage(this.id,data));
    setTimeout(()=>this.onload?.(),0);
  }
}
class Path2D{
  ops=[];
  rect(...a){this.ops.push(['rect',...a])}
  ellipse(...a){this.ops.push(['ellipse',...a])}
  closePath(){this.ops.push(['closePath'])}
  addPath(p){this.ops.push(...p.ops)}
}
class Canvas {
  id=++sequence; style={}; width=0;height=0;commands=[]; stack=[];
  state={fillStyle:'#000000',strokeStyle:'#000000',lineWidth:1,filter:'none',dash:[]};
  getContext(type){return type==='2d'?this:null}
  getBoundingClientRect(){return {width:this.clientWidth,height:this.clientHeight}}
  setPointerCapture(){}
  addEventListener(key,fn){events[key]=fn}
  save(){this.stack.push({...this.state});this.commands.push(['save'])}
  restore(){this.state=this.stack.pop();this.commands.push(['restore'])}
  setLineDash(dash){this.state.dash=dash}
  measureText(s){return {width:measure(s)}}
  createRadialGradient(x,y,_,a,b,r){return {x,y,r,stops:[],addColorStop(t,c){this.stops.push([t,c])}}}
  createImageData(width,height){return {width,height,data:new Uint8ClampedArray(width*height*4)}}
  getImageData(x,y,w,h){
    this.flush();const image=this.createImageData(w,h);pixels(this.id,image.data);drop(this.id);return image;
  }
  putImageData(image){this.flush();upload(this.id,image.width,image.height,image.data)}
  drawImage(src,...args){
    src.flush?.();
    // Tiles can be reused or released immediately after drawImage.
    this.commands.push(['image',this.state.filter,src.id,...args]);this.flush();
  }
  clip(path,mode){this.commands.push(['clip',path?.ops??null,mode==='evenodd'])}
  flush(){if(this.commands.length){paint(this.id,this.width,this.height,JSON.stringify(this.commands));this.commands=[]}}
}
for(const key of ['strokeStyle','fillStyle','lineWidth','filter'])
  Object.defineProperty(Canvas.prototype,key,{get(){return this.state[key]},set(v){this.state[key]=v}});
for(const op of ['beginPath','moveTo','lineTo','closePath','ellipse','arc','transform','setTransform','clearRect'])
  Canvas.prototype[op]=function(...args){this.commands.push([op,...args])};
for(const op of ['fill','stroke','fillRect','fillText','strokeText'])
  Canvas.prototype[op]=function(...args){this.commands.push([op,this.state[op.startsWith('stroke')?'strokeStyle':'fillStyle'],this.lineWidth,this.state.dash,...args])};
const main=new Canvas();
const document={hidden:false,body:{style:{}},addEventListener(){},
  getElementById:key=>key==='scene'?main:key==='load-status'?{set textContent(t){fail(t)}}:null,
  createElement:()=>new Canvas()};
const mapIds=new WeakMap();
function createGlobeRenderer(){
  if(!accelerated)return null;
  const tile=new Canvas();
  function draw(map,size,east,north,prime,light,emissive,casters){
    if(!mapIds.has(map)){
      const id=++sequence;mapIds.set(map,id);texture(id,map.width,map.height,map.data);
    }
    sphere(tile.id,mapIds.get(map),size,JSON.stringify({east,north,prime,light,emissive,casters}));
    return tile;
  }
  draw.release=map=>{if(mapIds.has(map)){forget(mapIds.get(map));mapIds.delete(map)}};
  return draw;
}
const spacecraftTile=new Canvas();
const OrrerySpacecraft={draw(family,model,size,view,light){
  if(!accelerated)return null;
  ship(spacecraftTile.id,family,size,JSON.stringify({view,light}));
  return spacecraftTile;
}};
