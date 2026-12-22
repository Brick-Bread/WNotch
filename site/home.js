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
function draw(svg){
 var ns="http://www.w3.org/2000/svg",id="h"+Math.random().toString(36).slice(2,7);
 var defs=svg.appendChild(document.createElementNS(ns,"defs"));
 return RIDGES.map(function(o,k){
  var g=defs.appendChild(document.createElementNS(ns,"linearGradient"));g.id=id+k;g.setAttribute("x2","0");g.setAttribute("y2","1");
  var a=g.appendChild(document.createElementNS(ns,"stop")),b=g.appendChild(document.createElementNS(ns,"stop"));b.setAttribute("offset",k<4?".62":"1");
  var pts=ridge(o[2],.52),d="M-60 1000";
  pts.forEach(function(v,i){d+="L"+(-60+i*1720/512).toFixed(1)+" "+(o[0]*900+v*o[1]).toFixed(1)});
  var p=svg.appendChild(document.createElementNS(ns,"path"));p.setAttribute("d",d+"L1660 1000Z");p.setAttribute("fill","url(#"+g.id+")");
  return {p:p,a:a,b:b};
 });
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
function light(layers,at){
 var i=0;while(i<LIGHT.length-2&&at>LIGHT[i+1][0])i++;
 var a=LIGHT[i],b=LIGHT[i+1],t=clamp((at-a[0])/(b[0]-a[0]),0,1);
 var c=[1,2,3,4].map(function(k){return a[k].map(function(v,j){return lerp(v,b[k][j],t)})});
 layers.forEach(function(l,k){
  var depth=[.2,.38,.57,.78,1][k];
  l.a.setAttribute("stop-color",mix(c[3],c[2],depth));
  l.b.setAttribute("stop-color",mix(c[3],c[2],k<4?depth*.42:1));
 });
 return {sky:mix(c[0],c[0],0),low:mix(c[1],c[1],0),white:at>3.25};
}
var hills=draw($("hills"));
all(".panel .hills").forEach(function(s){light(draw(s),3.1)});

/* ---- the notch */
var notch=$("notch"),pic=$("pic"),wanted={state:"music"},hovered=false,shown="";
var SIZE={music:[372,30],work:[286,30],ask:[384,104],done:[286,30],slim:[120,4]};
var GLOW={work:"rgba(10,132,255,.55)",ask:"rgba(255,159,10,.75)",done:"rgba(48,209,88,.6)",music:"rgba(190,90,250,.4)"};
var HOME={src:"media/app/home.webp",ratio:790/1120};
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
  round=look[2];if(pic.getAttribute("src")!==w.src)pic.src=w.src;
 }else{width=Math.min(size[0],innerWidth-40);height=size[1];if(w.state==="ask")round=24;if(w.state==="slim")round=2}
 notch.dataset.state=w.state;
 notch.classList.toggle("glass",w.style==="glassy"&&!(hovered&&w.src===HOME.src));
 notch.style.cssText="width:"+width+"px;height:"+height+"px;border-radius:0 0 "+round+"px "+round+"px;--bg:"+look[0]+";--fg:"+look[1]+";--glow:"+(GLOW[w.state]||"transparent");
}
function want(w){wanted=w;render()}
var timer;
function hover(on){clearTimeout(timer);timer=setTimeout(function(){hovered=on;render()},on?(wanted.state==="slim"?350:120):300)}
notch.addEventListener("pointerenter",function(e){if(e.pointerType==="mouse")hover(true)});
notch.addEventListener("pointerleave",function(e){if(e.pointerType==="mouse")hover(false)});
notch.addEventListener("click",function(e){if(e.target.tagName!=="BUTTON"&&wanted.state!=="ask"){clearTimeout(timer);hovered=!hovered||matchMedia("(hover:hover)").matches;render()}});
notch.addEventListener("keydown",function(e){if(e.target===notch&&(e.key==="Enter"||e.key===" ")){e.preventDefault();hovered=!hovered;render()}else if(e.key==="Escape"){hovered=false;render()}});

/* ---- the day */
var day=$("day"),screen_=$("screen"),term=$("term"),files=$("files"),web=$("web"),ghost=$("ghost"),cursor=$("cursor"),row=$("dragrow");
var says=all(".say"),lines=all("#lines>*"),tabs=all("#tabs>span"),clocks=all(".clock"),waiting=document.querySelector("#lines q");
var CLOCK=[[0,490],[1,686],[2.4,902],[3.4,1178],[4.4,1368],[9,1368]],answered=null,small=false;
function show(el,o){el.style.opacity=o;el.style.visibility=o>.01?"visible":"hidden"}
function at(el,x,y){el.style.transform="translate("+x.toFixed(1)+"px,"+y.toFixed(1)+"px)"}
// Answering or scrolling lets go of the notch: it opens again once the pointer comes back to it.
function letGo(){clearTimeout(timer);hovered=false}
$("allow").onclick=function(){letGo();answered="allow";frame()};
$("deny").onclick=function(){letGo();answered="deny";frame()};

function scene(s){
 var W=innerWidth,H=screen_.clientHeight,l=light(hills,s);
 screen_.style.setProperty("--sky1",l.sky);screen_.style.setProperty("--sky2",l.low);screen_.style.setProperty("--say",l.white?"#fff":"#14171a");
 if(!still)hills.forEach(function(h,k){h.p.setAttribute("transform","translate(0 "+(s*[2,5,9,15,24][k]).toFixed(1)+")")});

 var c=0;while(c<CLOCK.length-2&&s>CLOCK[c+1][0])c++;
 var m=Math.round(lerp(CLOCK[c][1],CLOCK[c+1][1],clamp((s-CLOCK[c][0])/(CLOCK[c+1][0]-CLOCK[c][0]),0,1)));
 var time=Math.floor(m/60)+":"+("0"+m%60).slice(-2);
 if(clocks[0].textContent!==time)clocks.forEach(function(t){t.textContent=time});

 says.forEach(function(e){
  var i=+e.dataset.in,o=+e.dataset.out,a=span(s,i,i+.22),b=span(s,o,o+.22);
  show(e,a*(1-b));
  var mid=e.classList.contains("low")||small?"":"translateY(-50%) ";
  e.style.transform=mid+"translateY("+(still?0:(1-a)*46-b*46).toFixed(1)+"px)";
 });

 // The agent.
 var tin=span(s,.62,1),tout=span(s,1.95,2.25);
 show(term,tin?1-span(s,2.05,2.25):0);at(term,0,(1-tin)*H*.9-tout*H*.5);
 var ask=s>1.42,go=s>1.76||answered,n=ask?(go?12:10):Math.floor(clamp((s-.95)/.045,1,10));
 if(s<1.3)answered=null;
 if(answered==="deny"&&s<1.95)n=10;
 lines.forEach(function(e,i){e.classList.toggle("show",i<n)});
 waiting.classList.toggle("gone",n>10);if(!waiting.classList.contains("gone"))waiting.textContent=answered==="deny"&&ask?"you said no":"waiting for permission";

 // The file.
 var fin=span(s,2.05,2.4),fout=span(s,2.98,3.2);
 show(files,fin?1-span(s,3.05,3.2):0);at(files,0,(1-fin)*H*.9-fout*H*.5);
 var drag=span(s,2.5,2.8),held=s>2.46&&s<2.86;
 row.classList.toggle("held",held);
 var box=row.getBoundingClientRect(),edge=screen_.getBoundingClientRect().top;
 var gx=lerp(box.left+46,W/2-40,drag),gy=lerp(box.top+14,edge+70,Math.pow(drag,1.25));
 show(ghost,held?1:0);at(ghost,gx,gy);

 // The browser: a window, then the whole screen.
 var win=span(s,3.12,3.4),full=span(s,3.45,3.72),wout=span(s,4.22,4.5);
 show(web,win?1-span(s,4.34,4.5):0);
 var k=lerp(small?.88:.62,1,full);
 web.style.height=(H-44)+"px";web.style.borderRadius=(9*(1-full)).toFixed(1)+"px";
 web.style.transform="translateY("+((1-win)*H*.9+wout*H*.6).toFixed(1)+"px) scale("+(k-wout*.12).toFixed(4)+")";
 var picked=s>3.98?(small?1:2):0;tabs.forEach(function(e,i){e.classList.toggle("on",i===picked)});

 // The pointer goes with whatever is happening.
 var cx=W*.72,cy=H*.7,co=0;
 if(s>2.36&&s<3){co=1;var up=span(s,2.36,2.48);cx=held||s>2.8?gx+14:lerp(W*.8,box.left+60,up);cy=held||s>2.8?gy+16:lerp(edge+H*.8,box.top+22,up);if(s>=2.86){cx=W/2-26+span(s,2.86,3)*120;cy=edge+86+span(s,2.86,3)*160}}
 else if(s>3.72&&s<4.3){co=span(s,3.72,3.78);var tb=tabs[small?1:2].getBoundingClientRect(),t=span(s,3.74,3.95);cx=lerp(W*.62,tb.left+tb.width*.55,t);cy=edge+lerp(H*.6,24,t)}
 else if(s>4.4){co=span(s,4.4,4.45)*(1-span(s,4.95,5.1));var r=span(s,4.42,4.6);cx=lerp(W*.66,W/2+30,r);cy=edge+lerp(H*.7,16,r)}
 cursor.style.opacity=co;cursor.style.visibility=co?"visible":"hidden";at(cursor,cx,cy);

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
function pictures(){if(loaded)return;loaded=true;["minimal","glassy","playful","techy"].forEach(function(s){["dark","light"].forEach(function(m){new Image().src="media/app/"+s+"-"+m+".webp"})})}

var queued=false;
function frame(){
 queued=false;small=innerWidth<=760;
 var H=innerHeight,d=day.getBoundingClientRect(),st=styles.getBoundingClientRect();
 if(d.bottom>0){
  // 0 to 5 over the length of the day, the last bit of it for looking at the open notch.
  var s=clamp(-d.top/(d.height-H),0,1)*5.2;
  scene(still?Math.round(s*2)/2+(s>.3?.02:0):s);
 }
 if(d.bottom<H*2)pictures();
 if(st.top<H*.55&&st.bottom>H*.45){
  var i=clamp(Math.floor((-st.top+H*.45)/H),0,3),name=panels[i].dataset.style;
  cursor.style.visibility="hidden";
  want({state:"pic",style:name,mode:mode,src:"media/app/"+name+"-"+mode+".webp",ratio:1.1,tall:true});
 }else if(st.bottom<=H*.45){cursor.style.visibility="hidden";want({state:"music"})}
 render();
}
function ask(){if(!queued){queued=true;requestAnimationFrame(frame)}}
addEventListener("scroll",function(){letGo();ask()},{passive:true});addEventListener("resize",ask);frame();
addEventListener("load",function(){new Image().src=HOME.src;new Image().src="media/app/shelf.webp"});

/* ---- the version, the downloads and the plugins */
function latest(r){
 var a=(r.assets||[]).find(function(x){return /^Notch-Setup-.*\.exe$/i.test(x.name)});
 all("[data-dl]").forEach(function(e){if(a)e.href=a.browser_download_url});
 all("[data-ver]").forEach(function(e){e.textContent="Version "+r.tag_name.replace(/^v/,"")+(a&&a.size?", "+Math.round(a.size/1048576)+" MB":"")+". Free and open source, for Windows 10 and 11"});
}
function total(n){if(n>0)$("total").textContent="Downloaded "+n.toLocaleString("en-GB")+" times so far."}
addEventListener("load",function(){(window.requestIdleCallback||setTimeout)(function(){
 fetch("plugins/registry.json").then(function(r){return r.json()}).then(function(j){
  var gone=j.revoked||[],list=$("names");list.textContent="";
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
