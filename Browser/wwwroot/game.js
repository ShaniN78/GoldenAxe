const $=s=>document.querySelector(s), play=$('#play'), screenBox=$('#screen');
const ctx=$('canvas').getContext('2d',{alpha:false}), frame=ctx.createImageData(320,224);
const rgba=new Uint32Array(frame.data.buffer);
let game, runtime, running=false, last=0, toast;
function notice(message){
  $('#notice').textContent=message;
  clearTimeout(toast); toast=setTimeout(()=>$('#notice').textContent='',3500);
}
function fail(e){
  console.error(e); running=false; $('#cover').hidden=false;
  play.disabled=false;play.textContent='Retry';play.onclick=()=>location.reload();
  $('#notice').textContent=String(e).slice(0,160);
}
function read(k){try{return localStorage.getItem('ga.v1.'+k)||''}catch{return ''}}
function store(k,v){try{localStorage.setItem('ga.v1.'+k,v)}catch{notice('Browser storage unavailable. Saves last only this session.')}}
let ac,bus,muted=false,paused=false,track=-1,source,gain;
const clips=new Map();
function unlock(){
  if(!window.AudioContext)return;
  if(!ac){ac=new AudioContext();bus=ac.createGain();bus.connect(ac.destination);bus.gain.value=muted?0:1}
  if(!paused)ac.resume().catch(()=>{});
}
function clip(id){
  if(!clips.has(id)) clips.set(id,fetch('audio/s'+id.toString(16).padStart(2,'0')+'.mp3')
    .then(r=>r.arrayBuffer()).then(buf=>ac.decodeAudioData(buf)).catch(e=>{console.warn(e);return null}));
  return clips.get(id);
}
async function effect(id,pan,volume){
  if(!ac||muted)return;
  const buffer=await clip(id); if(!buffer)return;
  const node=ac.createBufferSource(),g=ac.createGain(),p=ac.createStereoPanner();
  node.buffer=buffer;g.gain.value=volume;p.pan.value=2*pan-1;
  node.connect(g).connect(p).connect(bus);node.start();
}
function music(id,volume,start,end){
  if(!ac)return;
  if(id!==track){
    source?.stop(); source=null;track=id;
    gain=ac.createGain();gain.connect(bus);
    const target=gain;
    if(id)clip(id).then(buffer=>{
      if(!buffer||gain!==target)return;
      source=ac.createBufferSource();source.buffer=buffer;
      if(Number.isFinite(end)){source.loop=true;source.loopStart=start;source.loopEnd=Math.min(end,buffer.duration)}
      source.connect(target);source.start();
    });
  }
  gain.gain.value=volume;
}
function pause(value){paused=value;if(ac)(paused||document.hidden?ac.suspend():ac.resume()).catch(()=>{})}
const held=new Map();
function input(token,key,down){
  if(!running)return;
  if(down && key==='F9' && !read('save'))notice('No browser checkpoint found');
  if(down){
    if(held.has(token))return;
    if(![...held.values()].includes(key))game.Input(key,true);
    held.set(token,key);
  }else if(held.delete(token)&&![...held.values()].includes(key))game.Input(key,false);
}
function tap(key){input('button',key,true);input('button',key,false)}
const keys={ArrowLeft:'Left',ArrowRight:'Right',ArrowDown:'Down',ArrowUp:'Up',KeyA:'A',KeyS:'S',KeyD:'D',KeyW:'W',KeyP:'P',KeyO:'O',KeyI:'I',KeyF:'F',KeyG:'G',KeyH:'H',Digit1:'D1',Digit2:'D2',Numpad1:'NumPad1',Numpad2:'NumPad2',Numpad3:'NumPad3',ShiftLeft:'LeftShift',ShiftRight:'RightShift',ControlLeft:'LeftCtrl',ControlRight:'RightCtrl',Space:'Space',Tab:'Tab',F5:'F5',F9:'F9',F12:'F12',Escape:'Escape',Pause:'Pause',Enter:'Enter'};
for(const type of ['keydown','keyup'])addEventListener(type,e=>{
  if(!running||((e.metaKey||e.altKey)&&type==='keydown'))return;
  if(e.code==='F2'){e.preventDefault();if(type==='keydown'&&!e.repeat)$('#crt').click();return}
  if(!keys[e.code])return;
  e.preventDefault();if(!e.repeat)input(e.code,keys[e.code],type==='keydown');
});
addEventListener('blur',()=>{held.clear();game?.Clear()});
document.onvisibilitychange=()=>{last=0;pause(paused)};
for(const btn of document.querySelectorAll('[data-key]')){
  btn.onpointerdown=e=>{e.preventDefault();btn.setPointerCapture(e.pointerId);input(e.pointerId,btn.dataset.key,true)};
  btn.onlostpointercapture=e=>input(e.pointerId,btn.dataset.key,false);
  btn.oncontextmenu=e=>e.preventDefault();
}
for(const btn of document.querySelectorAll('[data-tap]'))btn.onclick=()=>tap(btn.dataset.tap);
$('#audio').onclick=e=>{muted=!muted;if(bus)bus.gain.value=muted?0:1;e.target.textContent=muted?'Unmute':'Mute'};
$('#crt').onclick=e=>e.target.classList.toggle('on',screenBox.classList.toggle('crt'));
$('#full').onclick=async()=>{try{if(document.fullscreenElement)await document.exitFullscreen();else await document.documentElement.requestFullscreen()}catch{notice('Fullscreen unavailable here')}};
document.onfullscreenchange=()=>$('#full').textContent=document.fullscreenElement?'Exit fullscreen':'Fullscreen';
function poll(){
  let pad;
  try{pad=Array.from(navigator.getGamepads?.()||[]).find(Boolean)}catch{return}
  for(const [key,i,axis,sign] of mappings)
    input('pad'+key,key,!!pad && (!!pad.buttons[i]?.pressed || pad.axes[axis]*sign>.45));
}
const mappings=[['LeftShift',4],['S',2],['D',3],['A',1],['P',9],['Escape',8],['Up',12,1,-1],['Down',13,1,1],['Left',14,0,-1],['Right',15,0,1]];
function draw(now){
  try{
    if(!last||now-last>=15){
      poll();
      const ptr=game.Tick(last?(now-last)/1000:1/60)>>>0;last=now;
      const src=new Uint32Array(runtime.Module.HEAPU8.buffer,ptr,rgba.length);
      for(let i=0;i<src.length;i++){
        const c=src[i];rgba[i]=0xff000000|(c&0xff00)|((c&255)<<16)|((c>>>16)&255);
      }
      ctx.putImageData(frame,0,0);
    }
    requestAnimationFrame(draw);
  }catch(e){fail(e)}
}
async function init(){
  const {dotnet}=await import('./_framework/dotnet.js');
  runtime=await dotnet.create();
  runtime.setModuleImports('host',{music,effect,pause,store});
  game=(await runtime.getAssemblyExports('Browser.dll')).GoldenAxe.Port;
  play.textContent='Preparing arcade…';
  await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(()=>resolve())));
  game.Start(read('save'),read('hero'));
  play.disabled=false;play.textContent='Play';
  play.onclick=()=>{
    try{unlock()}catch(e){console.warn(e)}
    $('#cover').hidden=true;running=true;
    requestAnimationFrame(draw);
  };
  if(read('save')){
    const resume=document.createElement('button');
    resume.textContent='Load checkpoint';
    resume.onclick=()=>{play.click();tap('F9')};
    $('#cover').append(resume);
  }
  play.focus({preventScroll:true});
}
init().catch(fail);
