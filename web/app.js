(() => {
  const $ = (s) => document.querySelector(s);
  const $$ = (s) => [...document.querySelectorAll(s)];
  let socket = null, paired = false, editMode = false, toastTimer = 0, lastPointer = null, pointerStart = null, pointerMoved = false;
  const settings = JSON.parse(localStorage.getItem("keypanel-web-settings") || "{}");
  $("#pc-address").value = settings.host || window.location.hostname;
  $("#pc-pin").value = settings.pin || "";
  $("#pc-port").value = settings.port || "8765";
  const pages = {
    deck:["Macro Deck","Your most-used actions, one touch away."],
    media:["Media Center","Playback and audio controls for your PC."],
    apps:["Installed Apps","Launch applications installed on your Windows PC."],
    numpad:["Virtual Numpad","Send precise keystrokes to your Windows desktop."],
    mouse:["Mouse Control","A touch surface for cursor movement and clicks."],
    system:["System Monitor","A live view of your connected Windows device."]
  };
  function notify(message){const el=$("#toast");el.textContent=message;el.classList.add("show");clearTimeout(toastTimer);toastTimer=setTimeout(()=>el.classList.remove("show"),2400)}
  function setConnected(value,host=""){
    paired=value;$("#connection-pill").classList.toggle("online",value);$("#connection-text").textContent=value?"Connected":"Disconnected";
    $("#side-dot").classList.toggle("online",value);$("#side-host").textContent=value?host:"No PC connected";$("#side-state").textContent=value?"Windows Companion online":"Pair a Windows device";$("#mini-host").textContent=value?host:"Not paired";
    $("#system-host").textContent=value?host:"No device connected";$("#system-status").textContent=value?"Connected · receiving system telemetry":"Pair your Windows Companion to receive live system information.";
  }
  function send(data){
    if(!socket || socket.readyState!==WebSocket.OPEN || !paired){notify("Connect to your Windows PC first.");return false}
    socket.send(JSON.stringify(data));return true;
  }
  function connect(){
    const host=$("#pc-address").value.trim(),pin=$("#pc-pin").value.trim(),port=$("#pc-port").value.trim()||"8765";
    if(!host||!/^\d{6}$/.test(pin)){notify("Enter the PC address and six-digit PIN.");return}
    if(socket){try{socket.close()}catch{}}
    localStorage.setItem("keypanel-web-settings",JSON.stringify({host,pin,port}));
    $("#modal-note").textContent="Connecting to "+host+"…";
    try{socket=new WebSocket("ws://"+host+":"+port+"/keypanel/")}catch(e){$("#modal-note").textContent="Invalid address or browser connection error.";return}
    socket.onopen=()=>socket.send(JSON.stringify({type:"auth",pin}));
    socket.onmessage=(event)=>{
      let msg;try{msg=JSON.parse(event.data)}catch{return}
      if(msg.type==="auth.ok"){setConnected(true,host);$("#settings-modal").classList.remove("open");$("#modal-note").textContent="Connected.";notify("KeyPanel connected to "+host);requestMonitor();requestApps()}
      else if(msg.type==="auth.error"){setConnected(false);$("#modal-note").textContent="Pairing failed. Check the PIN and try again.";notify("Incorrect pairing PIN.");socket.close()}
      else if(msg.type==="monitor")updateMonitor(msg);
      else if(msg.type==="app.list")renderApps(msg.apps||[]);
      else if(msg.type==="error")notify(msg.message||"Command failed.");
    };
    socket.onerror=()=>{$("#modal-note").textContent="Could not reach the companion. Check the IP, firewall and network.";setConnected(false)};
    socket.onclose=()=>{setConnected(false);if($("#settings-modal").classList.contains("open"))$("#modal-note").textContent="Connection closed. Check that KeyPanel Companion is running."};
  }
  function requestMonitor(){send({type:"monitor.get"})}
  function requestApps(){if(send({type:"app.list"}))$("#apps-status").textContent="Scanning Start Menu shortcuts…";}
  function renderApps(apps){const grid=$("#apps-grid");grid.replaceChildren();apps.forEach((app,i)=>{const card=document.createElement("button");card.className="macro-card "+["blue","violet","cyan","amber","pink","green"][i%6];card.type="button";const icon=document.createElement("span");icon.className="tile-icon";icon.textContent="▣";const title=document.createElement("b");title.textContent=app.name;const hint=document.createElement("small");hint.textContent="Launch on Windows";card.append(icon,title,hint);card.addEventListener("click",()=>send({type:"app.open",id:app.id}));grid.append(card)});$("#apps-status").textContent=apps.length?apps.length+" Start Menu shortcuts found. Tap an app to open it on your PC.":"No Start Menu shortcuts were found on this PC."; }
  function updateMonitor(m){
    const cpu=Number.isFinite(m.cpu)?Math.max(0,Math.min(100,m.cpu)):0;
    const ram=m.ramTotalMb?Math.round(m.ramUsedMb/m.ramTotalMb*100):0;
    $("#cpu-value").innerHTML=(m.cpu==null?"—":cpu.toFixed(0))+"<em>%</em>";$("#cpu-bar").style.width=cpu+"%";
    $("#ram-value").innerHTML=ram+"<em>%</em>";$("#ram-bar").style.width=ram+"%";
    $("#ram-detail").textContent=m.ramUsedMb+" MB used of "+m.ramTotalMb+" MB";
    $("#mini-cpu").innerHTML=(m.cpu==null?"—":cpu.toFixed(0))+"<em>%</em>";$("#mini-cpu-bar").style.width=cpu+"%";
    $("#mini-ram").innerHTML=ram+"<em>%</em>";$("#mini-ram-bar").style.width=ram+"%";
    if(m.host){$("#mini-host").textContent=m.host;$("#system-host").textContent=m.host}
  }
  function openSettings(){$("#settings-modal").classList.add("open")}
  $("#open-settings").addEventListener("click",openSettings);$("#settings-top").addEventListener("click",openSettings);$("#close-settings").addEventListener("click",()=>$("#settings-modal").classList.remove("open"));
  $("#settings-modal").addEventListener("click",e=>{if(e.target.id==="settings-modal")e.currentTarget.classList.remove("open")});
  $("#connect-button").addEventListener("click",connect);
  function showView(view){
    if(!pages[view])return;
    $$(".view").forEach(v=>v.classList.toggle("active",v.id==="view-"+view));
    $$("[data-view]").forEach(b=>b.classList.toggle("active",b.dataset.view===view));
    $("#page-name").textContent=pages[view][0];$("#page-title").textContent=pages[view][0];$("#page-subtitle").textContent=pages[view][1];
    if(view==="system")requestMonitor();
  }
  $$("[data-view]").forEach(b=>b.addEventListener("click",()=>showView(b.dataset.view)));
  $$("[data-go]").forEach(b=>b.addEventListener("click",()=>showView(b.dataset.go)));
  $("#edit-toggle").addEventListener("click",()=>{editMode=!editMode;$("#edit-toggle").classList.toggle("editing",editMode);$("#edit-toggle").querySelector("span").textContent=editMode?"Done editing":"Edit deck";$("#macro-grid").classList.toggle("editing",editMode);$$(".macro-card").forEach(c=>c.draggable=editMode);notify(editMode?"Drag tiles to rearrange your deck.":"Deck layout saved.")});
  let dragged=null;
  $("#macro-grid").addEventListener("dragstart",e=>{if(!editMode)return;dragged=e.target.closest(".macro-card");if(dragged)e.dataTransfer.effectAllowed="move"});
  $("#macro-grid").addEventListener("dragover",e=>{if(editMode)e.preventDefault()});
  $("#macro-grid").addEventListener("drop",e=>{if(!editMode||!dragged)return;e.preventDefault();const target=e.target.closest(".macro-card");if(target&&target!==dragged){const cards=$$(".macro-card"),a=cards.indexOf(dragged),b=cards.indexOf(target);if(a<b)target.after(dragged);else target.before(dragged);saveOrder()}dragged=null});
  function saveOrder(){localStorage.setItem("keypanel-web-order",JSON.stringify($$(".macro-card").map(c=>c.outerHTML)))}
  // Restore a saved tile order by matching the stable action/app/media attributes.
  try{const order=JSON.parse(localStorage.getItem("keypanel-web-order")||"null");if(order){const keys=order.map(html=>{const t=document.createElement("div");t.innerHTML=html;const c=t.firstElementChild;return c&&[c.dataset.action,c.dataset.app,c.dataset.media].join("|")});keys.forEach(k=>{const card=$$(".macro-card").find(c=>[c.dataset.action,c.dataset.app,c.dataset.media].join("|")===k);if(card)$("#macro-grid").append(card)})}}catch{}
  $("#macro-grid").addEventListener("click",e=>{const card=e.target.closest(".macro-card");if(!card||editMode)return;const type=card.dataset.action;if(type==="media")send({type:"media",action:card.dataset.media});else if(type==="app.launch")send({type,app:card.dataset.app});else send({type})});
  $$("[data-media]").forEach(b=>b.addEventListener("click",()=>send({type:"media",action:b.dataset.media})));
  $$("#numpad [data-key]").forEach(b=>b.addEventListener("click",()=>send({type:"key.tap",key:b.dataset.key})));
  $$("[data-click]").forEach(b=>b.addEventListener("click",()=>send({type:"mouse.click",button:b.dataset.click})));
  $$("[data-scroll]").forEach(b=>b.addEventListener("click",()=>send({type:"mouse.scroll",delta:Number(b.dataset.scroll)})));
  const pad=$("#trackpad");
  pad.addEventListener("pointerdown",e=>{if(e.button!==0)return;pointerStart={x:e.clientX,y:e.clientY};lastPointer={x:e.clientX,y:e.clientY};pointerMoved=false;pad.setPointerCapture(e.pointerId)});
  pad.addEventListener("pointermove",e=>{if(!lastPointer)return;const rawX=e.clientX-lastPointer.x,rawY=e.clientY-lastPointer.y;if(Math.hypot(e.clientX-pointerStart.x,e.clientY-pointerStart.y)>7)pointerMoved=true;const dx=Math.round(rawX*1.5),dy=Math.round(rawY*1.5);lastPointer={x:e.clientX,y:e.clientY};if(dx||dy)send({type:"mouse.move",dx,dy})});
  pad.addEventListener("pointerup",()=>{if(pointerStart&&!pointerMoved)send({type:"mouse.click",button:"left"});lastPointer=null;pointerStart=null});
  ["pointercancel","lostpointercapture"].forEach(ev=>pad.addEventListener(ev,()=>{lastPointer=null;pointerStart=null}));
  const wheel=$("#scroll-wheel");
  const scrollBy=delta=>send({type:"mouse.scroll",delta:Math.max(-600,Math.min(600,Math.round(delta)))});
  wheel.addEventListener("wheel",e=>{e.preventDefault();scrollBy(e.deltaY)}, {passive:false});
  let wheelY=null;
  wheel.addEventListener("pointerdown",e=>{wheelY=e.clientY;wheel.setPointerCapture(e.pointerId)});
  wheel.addEventListener("pointermove",e=>{if(wheelY===null)return;const dy=e.clientY-wheelY;wheelY=e.clientY;if(Math.abs(dy)>1)scrollBy(dy*4)});
  ["pointerup","pointercancel","lostpointercapture"].forEach(ev=>wheel.addEventListener(ev,()=>wheelY=null));
  pad.addEventListener("wheel",e=>{e.preventDefault();scrollBy(e.deltaY)}, {passive:false});
  $("#refresh-monitor").addEventListener("click",requestMonitor);
  $("#refresh-apps").addEventListener("click",requestApps);
  setConnected(false);
  if(settings.host&&settings.pin){$("#modal-note").textContent="Saved PC details are ready. Tap Connect to pair.";$("#settings-modal").classList.add("open")}
  if("serviceWorker" in navigator && location.protocol!=="file:")navigator.serviceWorker.register("./sw.js").catch(()=>{});
  setInterval(()=>{if(paired)requestMonitor()},5000);
})();