(function(){
"use strict";
var $=function(id){return document.getElementById(id)},all=function(q,r){return [].slice.call((r||document).querySelectorAll(q))};
var still=matchMedia("(prefers-reduced-motion:reduce)").matches;
var clamp=function(v,a,b){return v<a?a:v>b?b:v},lerp=function(a,b,t){return a+(b-a)*t};
var span=function(v,a,b){var t=clamp((v-a)/(b-a),0,1);return t*t*(3-2*t)};

/* ---- the hills: ridges broken up again and again, as real ones are, paler the further off */
var RIDGES=[[.50,120,7],[.575,130,21],[.655,110,4],[.75,120,33],[.875,90,12]];
function ridge(seed,rough){
 var r=seed*7919%2147483647,rnd=function(){r=r*48271%2147483647;return r/2147483647-.5};
 var pts=[rnd(),rnd()],amp=1;
 while(pts.length<513){var n=[];for(var i=0;i<pts.length-1;i++)n.push(pts[i],(pts[i]+pts[i+1])/2+rnd()*amp);n.push(pts[pts.length-1]);pts=n;amp*=rough}
 return pts;
}
var hex=function(h){return [1,3,5].map(function(i){return parseInt(h.substr(i,2),16)})};
var mix=function(a,b,t){return "rgb("+a.map(function(v,i){return Math.round(lerp(v,b[i],t))})+")"};
/* sky top, sky bottom, near hill, haze, white text? */
var LIGHT=[
 [0,"#bccdd6","#efe5d6","#2f4a4c","#dfdfd6",0],
 [1,"#93b8cd","#dbe8ea","#27474a","#cfdfe1",0],
 [2.4,"#88aebf","#eadfc4","#36503f","#dcd8c2",0],
 [3.4,"#4c5a78","#d99a70","#262b3a","#b98a77",1],
 [4.4,"#0c1422","#27394f","#080d15","#22344a",1],
 [9,"#0c1422","#27394f","#080d15","#22344a",1]].map(function(l){return [l[0],hex(l[1]),hex(l[2]),hex(l[3]),hex(l[4]),l[5]]});
var SHAPES=RIDGES.map(function(o){return ridge(o[2],.52).map(function(v){return o[0]*900+v*o[1]})});
/* Paints the sky and the ridges from..to for one time of day, filling the canvas as a wallpaper would. */
function paint(c,W,H,l,from,to){
 // The far ridges are in haze: half the pixels are plenty.
 var q=Math.min(1,1920/W)*(to===3?.5:1),g=c.getContext("2d"),k=Math.max(W/1600,H/900);
 c.width=Math.round(W*q);c.height=Math.round(H*q);g.scale(q,q);
 if(!from){var sky=g.createLinearGradient(0,0,0,H*.72);sky.addColorStop(0,mix(l[1],l[1],0));sky.addColorStop(1,mix(l[2],l[2],0));g.fillStyle=sky;g.fillRect(0,0,W,H)}
 g.translate((W-1600*k)/2,H-900*k);g.scale(k,k);
 for(var n=from;n<to;n++){
  var y=SHAPES[n],depth=[.2,.38,.57,.78,1][n],f=g.createLinearGradient(0,Math.min.apply(0,y),0,1000);
  f.addColorStop(0,mix(l[4],l[3],depth));f.addColorStop(n<4?.62:1,mix(l[4],l[3],n<4?depth*.42:1));
  g.fillStyle=f;g.beginPath();g.moveTo(-60,1000);
  for(var i=0;i<y.length;i++)g.lineTo(-60+i*1720/512,y[i]);
  g.lineTo(1660,1000);g.fill();
 }
}
/* The hills behind the glassy style. */
var DUSK=[0,hex("#5e7f93"),hex("#d9b99a"),hex("#2b323c"),hex("#c4a392")];
/* The day is a stack of these, morning at the bottom: fading one in over the last is all a frame has to do. */
var TIMES=LIGHT.slice(0,5),far=[],near=[],painted="";
["far","near"].forEach(function(id){var box=$(id);TIMES.forEach(function(){(id==="far"?far:near).push(box.appendChild(document.createElement("canvas")))})});
var due=0;
function hills(W,H){
 if(painted===W+"x"+H||due)return;
 // Once the window has stopped changing size; until then the old ones are stretched.
 if(painted){due=setTimeout(function(){due=0;repaint(screen_.clientWidth,screen_.clientHeight)},150);return}
 repaint(W,H);
}
function repaint(W,H){
 painted=W+"x"+H;
 paint($("dusk"),W,H,DUSK,0,5);
 TIMES.forEach(function(l,i){paint(far[i],W,H,l,0,3);paint(near[i],W,H,l,3,5)});
}
function light(at){
 TIMES.forEach(function(l,i){
  var o=i?clamp((at-TIMES[i-1][0])/(l[0]-TIMES[i-1][0]),0,1):1,over=i<4&&at>=TIMES[i+1][0];
  [far[i],near[i]].forEach(function(c){put(c,"opacity",o);put(c,"visibility",o&&!over?"visible":"hidden")});
 });
}
/* Writing a style costs something even when it is what it was. */
function put(el,name,v){v=String(v);var was=el.was||(el.was={});if(was[name]!==v){was[name]=v;el.style[name]=v}}

/* ---- the notch */
var notch=$("notch"),pics=$("pics"),wanted={state:"music"},hovered=false,shown="";
var SIZE={music:[372,30],work:[286,30],ask:[384,104],done:[286,30],slim:[120,4]};
var GLOW={work:"rgba(10,132,255,.55)",ask:"rgba(255,159,10,.75)",done:"rgba(48,209,88,.6)",music:"rgba(190,90,250,.4)"};
var HOME={src:"media/app/home.webp",ratio:790/1120};
/* Every picture has its own element and is decoded ahead, so none has to be unpacked while the page moves. */
var held={};
function picture(src){
 if(!held[src]){var i=held[src]=new Image();i.alt="";i.decoding="async";i.src=src;pics.appendChild(i);if(i.decode)i.decode().catch(function(){})}
 return held[src];
}
function showPicture(src){picture(src);for(var s in held)held[s].classList.toggle("on",s===src)}
var STYLE={
 minimal:{dark:["#000","#f5f5f5",30],light:["#fff","#111",30]},
 glassy:{dark:["rgba(22,20,30,.48)","#fff",32],light:["rgba(247,247,251,.62)","#16161c",32]},
 playful:{dark:["#121212","#f4f1ea",32],light:["#f4f1ea","#111",32]},
 techy:{dark:["#0a0b0d","#e8eaed",9],light:["#fbfbfc","#111",9]}};
function render(){
 var w=wanted;
 if(hovered&&w.state!=="pic"&&w.state!=="ask")w={state:"pic",src:HOME.src,ratio:HOME.ratio,style:w.style,mode:w.mode};
 var key=JSON.stringify(w)+innerWidth+"x"+innerHeight;
 if(key===shown)return;shown=key;
 var look=STYLE[w.style||"minimal"][w.mode||"dark"],round=14;
 if(hovered&&w.src===HOME.src)look=STYLE.minimal.dark;
 var size=SIZE[w.state],width,height;
 if(w.state==="pic"){
  width=Math.min(w.tall?500:580,innerWidth-24);height=width*w.ratio;
  if(w.tall)height=Math.min(height,innerHeight*(innerWidth<760?.62:.8));
  else height=Math.min(height,innerHeight*.6);
  round=look[2];showPicture(w.src);
 }else{width=Math.min(size[0],innerWidth-40);height=size[1];if(w.state==="ask")round=24;if(w.state==="slim")round=2}
 notch.dataset.state=w.state;$("open").setAttribute("aria-expanded",w.state==="pic");
 notch.classList.toggle("glass",w.style==="glassy"&&!(hovered&&w.src===HOME.src));
 notch.style.cssText="width:"+width+"px;height:"+height+"px;border-radius:0 0 "+round+"px "+round+"px;--bg:"+look[0]+";--fg:"+look[1]+";--glow:"+(GLOW[w.state]||"transparent");
}
function want(w){wanted=w}
var timer;
function hover(on){clearTimeout(timer);timer=setTimeout(function(){hovered=on;render()},on?(wanted.state==="slim"?350:120):300)}
notch.addEventListener("pointerenter",function(e){if(e.pointerType==="mouse")hover(true)});
notch.addEventListener("pointerleave",function(e){if(e.pointerType==="mouse")hover(false)});
notch.addEventListener("click",function(e){if(e.target!==$("allow")&&e.target!==$("deny")&&wanted.state!=="ask"){clearTimeout(timer);hovered=!hovered||(e.detail>0&&matchMedia("(hover:hover)").matches);render()}});
notch.addEventListener("keydown",function(e){if(e.key==="Escape"){hovered=false;render()}});

/* ---- the day */
var day=$("day"),screen_=$("screen"),term=$("term"),files=$("files"),web=$("web"),ghost=$("ghost"),cursor=$("cursor"),row=$("dragrow");
var says=all(".say"),lines=all("#lines>*"),tabs=all("#tabs>span"),clocks=all(".clock"),waiting=document.querySelector("#lines q");
var CLOCK=[[0,490],[1,686],[2.4,902],[3.4,1178],[4.4,1368],[9,1368]],answered=null,small=false;
function show(el,o){put(el,"opacity",o.toFixed(3));put(el,"visibility",o>.01?"visible":"hidden")}
function at(el,x,y){put(el,"transform","translate3d("+x.toFixed(2)+"px,"+y.toFixed(2)+"px,0)")}
// Answering or scrolling lets go of the notch: it opens again once the pointer comes back to it.
function letGo(){clearTimeout(timer);hovered=false}
$("allow").onclick=function(){letGo();answered="allow";frame()};
$("deny").onclick=function(){letGo();answered="deny";frame()};

function scene(s){
 var W=screen_.clientWidth,H=screen_.clientHeight;
 light(s);
 put(screen_,"color",s>3.25?"#fff":"#14171a");
 if(!still)put($("near"),"transform","translate3d(0,"+(s*18).toFixed(2)+"px,0)");

 var c=0;while(c<CLOCK.length-2&&s>CLOCK[c+1][0])c++;
 var m=Math.round(lerp(CLOCK[c][1],CLOCK[c+1][1],clamp((s-CLOCK[c][0])/(CLOCK[c+1][0]-CLOCK[c][0]),0,1)));
 var time=Math.floor(m/60)+":"+("0"+m%60).slice(-2);
 if(clocks[0].textContent!==time)clocks.forEach(function(t){t.textContent=time});

 says.forEach(function(e){
  var i=+e.dataset.in,o=+e.dataset.out,a=span(s,i,i+.22),b=span(s,o,o+.22);
  show(e,a*(1-b));
  var mid=e.classList.contains("low")||small?"":"translateY(-50%) ";
  put(e,"transform",mid+"translate3d(0,"+(still?0:(1-a)*46-b*46).toFixed(2)+"px,0)");
 });

 // The agent.
 var tin=span(s,.62,1),tout=span(s,1.95,2.25);
 show(term,tin?1-span(s,2.05,2.25):0);at(term,0,(1-tin)*H*.9-tout*H*.5);
 var ask=s>1.42,go=s>1.76||answered,n=ask?(go?12:10):Math.floor(clamp((s-.95)/.045,1,10));
 if(s<1.3)answered=null;
 if(answered==="deny"&&s<1.95)n=10;
 lines.forEach(function(e,i){e.classList.toggle("show",i<n)});
 waiting.classList.toggle("gone",n>10);
 var note=answered==="deny"&&ask?"you said no":"waiting for permission";
 if(n<=10&&waiting.textContent!==note)waiting.textContent=note;

 // The file.
 var fin=span(s,2.05,2.4),fout=span(s,2.98,3.2);
 show(files,fin?1-span(s,3.05,3.2):0);at(files,0,(1-fin)*H*.9-fout*H*.5);
 var drag=span(s,2.5,2.8),held=s>2.46&&s<2.86;
 row.classList.toggle("held",held);
 var box=s>2.3&&s<3.1?row.getBoundingClientRect():{left:0,top:0},boxTop=box.top-screen_.getBoundingClientRect().top;
 var gx=lerp(box.left+46,W/2-40,drag),gy=lerp(boxTop+14,70,Math.pow(drag,1.25));
 show(ghost,held?1:0);at(ghost,gx,gy);

 // The browser: a window, then the whole screen.
 var win=span(s,3.12,3.44),full=span(s,3.34,3.72),wout=span(s,4.22,4.5);
 show(web,win?1-span(s,4.34,4.5):0);
 var k=lerp(small?.88:.62,1,full);
 put(web,"borderRadius",full<1?"9px":"0px");
 put(web,"transform","translate3d(0,"+((1-win)*H*.9+wout*H*.6).toFixed(2)+"px,0) scale("+(k-wout*.12).toFixed(4)+")");
 var picked=s>3.98?(small?1:2):0;tabs.forEach(function(e,i){e.classList.toggle("on",i===picked)});

 // The pointer goes with whatever is happening.
 var cx=W*.72,cy=H*.7,co=0;
 if(s>2.36&&s<3){co=span(s,2.36,2.41)*(1-span(s,2.93,3));var up=span(s,2.36,2.46);cx=held||s>2.8?gx+14:lerp(W*.8,box.left+60,up);cy=held||s>2.8?gy+16:lerp(H*.8,boxTop+22,up);if(s>=2.86){cx=W/2-26+span(s,2.86,3)*120;cy=86+span(s,2.86,3)*160}}
 else if(s>3.72&&s<4.3){co=span(s,3.72,3.78)*(1-span(s,4.2,4.3));var tb=tabs[small?1:2].getBoundingClientRect(),t=span(s,3.74,3.95);cx=lerp(W*.62,tb.left+tb.width*.55,t);cy=lerp(H*.6,24,t)}
 else if(s>4.4){co=span(s,4.4,4.45)*(1-span(s,4.95,5.1));var r=span(s,4.42,4.6);cx=lerp(W*.66,W/2+30,r);cy=lerp(H*.7,16,r)}
 show(cursor,co);at(cursor,cx,cy);

 if(s<.9)want({state:"music"});
 else if(!ask)want({state:"work"});
 else if(!go)want({state:"ask"});
 else if(s<2.15)want({state:answered==="deny"&&s<1.95?"work":"done"});
 else if(s>2.66&&s<3.04)want({state:"pic",src:"media/app/shelf.webp",ratio:381/1120});
 else if(s>3.68&&s<4.34)want({state:"slim"});
 else if(s>4.6)want({state:"pic",src:HOME.src,ratio:HOME.ratio});
 else want({state:"music"});
}

/* ---- styles, and the rest */
var styles=$("styles"),panels=all(".panel"),mode="dark";
all(".mode button").forEach(function(b){b.onclick=function(){mode=b.dataset.mode;all(".mode button").forEach(function(x){x.setAttribute("aria-pressed",x===b)});frame()}});
var loaded=false;
function pictures(){if(loaded)return;loaded=true;["minimal","glassy","playful","techy"].forEach(function(s){["dark","light"].forEach(function(m){picture("media/app/"+s+"-"+m+".webp")})})}

/* A wheel moves the page in steps. The day runs after it instead of jumping with it, at the same pace on any display. */
var queued=false,now=null,last=0,PACE=95;
function frame(t){
 var running=typeof t==="number";if(running)queued=false;
 small=innerWidth<=760;
 var H=innerHeight,d=day.getBoundingClientRect(),st=styles.getBoundingClientRect();
 hills(screen_.clientWidth,screen_.clientHeight);
 if(d.bottom>0){
  var to=clamp(-d.top/(d.height-H),0,1)*5.2;
  if(still){now=Math.round(to*2)/2+(to>.3?.02:0);scene(now)}
  else{
   if(now===null||Math.abs(to-now)>1.2)now=to; // Come back to, or jumped: no need to play all of it.
   else if(running){now+=(to-now)*(1-Math.exp(-clamp(last?t-last:16,1,50)/PACE));if(Math.abs(to-now)<.0006)now=to}
   scene(now);
   last=now===to?0:running?t:last;
   if(now!==to)ask();
  }
 }else{now=null;last=0}
 if(d.bottom<H*2)pictures();
 if(st.top<H*.55&&st.bottom>H*.45){
  var i=clamp(Math.floor((-st.top+H*.45)/H),0,3),name=panels[i].dataset.style;
  show(cursor,0);
  want({state:"pic",style:name,mode:mode,src:"media/app/"+name+"-"+mode+".webp",ratio:1.1,tall:true});
 }else if(st.bottom<=H*.45){show(cursor,0);want({state:"music"})}
 render();
}
function ask(){if(!queued){queued=true;requestAnimationFrame(frame)}}
addEventListener("scroll",function(){letGo();ask()},{passive:true});addEventListener("resize",ask);frame();
addEventListener("load",function(){picture(HOME.src);picture("media/app/shelf.webp")});

/* ---- the version, the downloads and the plugins */
function latest(r){
 var a=(r.assets||[]).find(function(x){return /^Notch-Setup-.*\.exe$/i.test(x.name)});
 all("[data-dl]").forEach(function(e){if(a)e.href=a.browser_download_url});
 all("[data-ver]").forEach(function(e){e.textContent="Version "+r.tag_name.replace(/^v/,"")+(a&&a.size?", "+Math.round(a.size/1048576)+" MB":"")+". Free and open source, for Windows 10 and 11"});
}
function total(n){if(n>0)$("total").textContent="Downloaded "+n.toLocaleString("en-GB")+" times so far."}
addEventListener("load",function(){(window.requestIdleCallback||setTimeout)(function(){
 fetch("plugins/registry.json").then(function(r){return r.json()}).then(function(j){
  var gone=(j.revoked||[]).filter(function(r){return !r.sha256}).map(function(r){return r.id||r}),list=$("names");list.textContent="";
  j.plugins.filter(function(p){return gone.indexOf(p.id)<0}).forEach(function(p){
   var a=document.createElement("a"),b=document.createElement("b"),t=document.createElement("span");
   a.href="plugins.html";b.textContent=p.name;t.textContent=p.description.split(/(?<=[.:])\s/)[0].replace(/[.:]$/,"");
   a.append(b,t);var li=document.createElement("li");li.append(a);list.append(li);
  });
 }).catch(function(){});
 // Kept for ten minutes, so moving between pages does not ask GitHub again.
 var kept=null;try{kept=JSON.parse(sessionStorage.getItem("notch.api2"))}catch(e){}
 if(kept&&Date.now()-kept.t<6e5){latest(kept.latest);total(kept.total);return}
 var get=function(u){return fetch("https://api.github.com/repos/Brick-Bread/WNotch/"+u).then(function(r){return r.ok?r.json():null})};
 Promise.all([get("releases/latest"),get("releases?per_page=100")]).then(function(v){
  var n=0;(v[1]||[]).forEach(function(r){(r.assets||[]).forEach(function(a){if(/^Notch-Setup-.*\.exe$/i.test(a.name))n+=a.download_count})});
  if(v[0])latest(v[0]);total(n);
  if(v[0]&&v[1])try{sessionStorage.setItem("notch.api2",JSON.stringify({t:Date.now(),total:n,latest:{tag_name:v[0].tag_name,assets:v[0].assets.map(function(a){return{name:a.name,size:a.size,browser_download_url:a.browser_download_url}})}}))}catch(e){}
 }).catch(function(){});
},{timeout:2500})});
})();
