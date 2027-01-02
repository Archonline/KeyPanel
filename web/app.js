(() => {
  const $ = (s) => document.querySelector(s);
  const WEB_BUILD_ID = "2027.01.02-pomodoro-visualizer-1";
  const $$ = (s) => [...document.querySelectorAll(s)];
  const readJSON = (key, fallback) => { try { const value=localStorage.getItem(key); return value ? JSON.parse(value) : fallback; } catch { return fallback; } };
  let socket = null, paired = false, editMode = false, toastTimer = 0, lastPointer = null, pointerStart = null, pointerMoved = false, reconnectTimer = null, keepAliveTimer = null, reconnectAttempts = 0, manualDisconnect = false, connectionConfig = null, authenticated = false;
  const settings = readJSON("keypanel-web-settings", {});
  const packagedAndroid = window.location.hostname === "appassets.androidplatform.net" || window.location.protocol === "file:";
  $("#pc-address").value = settings.host || (packagedAndroid ? "" : window.location.hostname);
  // PIN persistence is opt-in because this pairing credential is stored in this browser profile.
  const rememberedPin = localStorage.getItem("keypanel-remembered-pin") || "";
  $("#remember-pin").checked = !!rememberedPin;
  $("#pc-pin").value = rememberedPin;
  $("#pc-port").value = settings.port || "8765";
  const pages = {
    deck:["Control Space","Your most-used actions, one touch away."],
    media:["Media Center","Playback and audio controls for your PC."],
    apps:["Apps","Launch applications installed on your Windows PC."],
    numpad:["Numpad","Send precise keystrokes to your Windows desktop."],
    mouse:["Mouse","A touch surface for cursor movement and clicks."],
    system:["System","A live view of your connected Windows device."]
  };
  let activeProfile=localStorage.getItem("keypanel-profile")||"Default", editIndex=-1, idleTimer=null, expandTimer=null, activeView="deck", macroTarget="deck", surfaceMacros=readJSON("keypanel-surface-macros",{numpad:[],mouse:[]}), mouseMacrosEditMode=false, appsEditMode=false, appEdits=readJSON("keypanel-app-edits",{}), appOrder=readJSON("keypanel-app-order",[]), currentApps=[];
  let appProfiles=readJSON("keypanel-app-profiles",{});
  if(!appProfiles||typeof appProfiles!=="object"||Array.isArray(appProfiles))appProfiles={};
  let activeAppProfile=localStorage.getItem("keypanel-active-app-profile")||"All apps";
  const baseMacros=[...$("#macro-grid").children].map(e=>({label:e.querySelector("b").textContent,icon:e.querySelector(".tile-icon").textContent,sub:e.querySelector("small").textContent,color:[...e.classList].find(x=>["blue","violet","cyan","amber","pink","green","red"].includes(x))||"blue",action:e.dataset.action,app:e.dataset.app,media:e.dataset.media}));
  const profilePresets={
    Default:baseMacros,
    Streaming:[
      {label:"Start streaming",icon:"🔴",sub:"Ctrl+Alt+S",color:"red",action:"hotkey",command:"Ctrl+Alt+S"},
      {label:"OBS Studio",icon:"🎥",sub:"Launch OBS",color:"violet",action:"app.launch",app:"obs"},
      {label:"Mute microphone",icon:"🎙",sub:"Ctrl+Shift+M",color:"cyan",action:"hotkey",command:"Ctrl+Shift+M"},
      {label:"Play / Pause",icon:"▶",sub:"Media playback",color:"green",action:"media",media:"playPause"},
      {label:"Volume Down",icon:"🔉",sub:"Audio control",color:"blue",action:"media",media:"volumeDown"},
      {label:"Volume Up",icon:"🔊",sub:"Audio control",color:"blue",action:"media",media:"volumeUp"},
      {label:"Task Manager",icon:"◫",sub:"System processes",color:"amber",action:"pc.taskManager"},
      {label:"Lock PC",icon:"♙",sub:"Secure desktop",color:"red",action:"pc.lock"}
    ],
    Coding:[
      {label:"VS Code",icon:"💻",sub:"Launch Visual Studio Code",color:"blue",action:"app.launch",app:"code"},
      {label:"Terminal",icon:"⌨",sub:"Launch Windows Terminal",color:"green",action:"app.launch",app:"terminal"},
      {label:"Task Manager",icon:"◫",sub:"System processes",color:"violet",action:"pc.taskManager"},
      {label:"File Explorer",icon:"▰",sub:"Browse files",color:"blue",action:"pc.explorer"},
      {label:"Run",icon:"⚡",sub:"Win+R",color:"amber",action:"hotkey",command:"Win+R"},
      {label:"Copy",icon:"▣",sub:"Ctrl+C",color:"cyan",action:"hotkey",command:"Ctrl+C"},
      {label:"Paste",icon:"📋",sub:"Ctrl+V",color:"cyan",action:"hotkey",command:"Ctrl+V"},
      {label:"Lock PC",icon:"♙",sub:"Secure desktop",color:"red",action:"pc.lock"}
    ],
        "Drawing Tools":[
      {label:"Brush",icon:"🖌",sub:"B",color:"blue",action:"hotkey",command:"B"},
      {label:"Eraser",icon:"▱",sub:"E",color:"pink",action:"hotkey",command:"E"},
      {label:"New layer",icon:"▧",sub:"Ctrl+Shift+N",color:"violet",action:"hotkey",command:"Ctrl+Shift+N"},
      {label:"Move",icon:"✥",sub:"V",color:"cyan",action:"hotkey",command:"V"},
      {label:"Select",icon:"⬚",sub:"M",color:"amber",action:"hotkey",command:"M"},
      {label:"Lasso",icon:"◌",sub:"L",color:"violet",action:"hotkey",command:"L"},
      {label:"Fill",icon:"▨",sub:"G",color:"green",action:"hotkey",command:"G"},
      {label:"Undo",icon:"↶",sub:"Ctrl+Z",color:"blue",action:"hotkey",command:"Ctrl+Z"},
      {label:"Redo",icon:"↷",sub:"Ctrl+Shift+Z",color:"cyan",action:"hotkey",command:"Ctrl+Shift+Z"},
      {label:"Deselect",icon:"▢",sub:"Ctrl+D",color:"red",action:"hotkey",command:"Ctrl+D"}
    ],
    "Video Editing":[
      {label:"Play / Pause",icon:"▶",sub:"Playback",color:"green",action:"media",media:"playPause"},
      {label:"Previous",icon:"◀◀",sub:"Previous track",color:"blue",action:"media",media:"previous"},
      {label:"Next",icon:"▶▶",sub:"Next track",color:"blue",action:"media",media:"next"},
      {label:"Save project",icon:"💾",sub:"Ctrl+S",color:"cyan",action:"hotkey",command:"Ctrl+S"},
      {label:"Undo",icon:"↶",sub:"Ctrl+Z",color:"violet",action:"hotkey",command:"Ctrl+Z"},
      {label:"Redo",icon:"↷",sub:"Ctrl+Y",color:"violet",action:"hotkey",command:"Ctrl+Y"},
      {label:"File Explorer",icon:"▰",sub:"Browse media files",color:"amber",action:"pc.explorer"},
      {label:"Volume",icon:"🔊",sub:"Volume up",color:"green",action:"media",media:"volumeUp"}
    ]
  };
  let profiles=readJSON("keypanel-profiles",{});
  if(!profiles||typeof profiles!=="object"||Array.isArray(profiles))profiles={};
  for(const [name,preset] of Object.entries(profilePresets)){
    if(!Array.isArray(profiles[name])||profiles[name].length===0)profiles[name]=preset.map(m=>({...m}));
  }
  const namedProfiles=["Streaming","Coding","Video Editing","Drawing Tools"];
  if(namedProfiles.every(name=>JSON.stringify(profiles[name])===JSON.stringify(profiles.Default))){
    for(const name of namedProfiles)profiles[name]=profilePresets[name].map(m=>({...m}));
  }
  if(!Array.isArray(profiles.Default))profiles.Default=baseMacros.map(m=>({...m}));
  localStorage.setItem("keypanel-profiles",JSON.stringify(profiles));
  if(!Array.isArray(profiles[activeProfile]))activeProfile="Default";
  let macros=profiles[activeProfile].map(m=>({...m}));
  function logCommand(message){$("#command-message").textContent=message;$("#command-time").textContent=new Date().toLocaleTimeString()}
  function persistMacros(){profiles[activeProfile]=macros;localStorage.setItem("keypanel-profiles",JSON.stringify(profiles));localStorage.setItem("keypanel-profile",activeProfile)}
  function persistSurfaceMacros(){localStorage.setItem("keypanel-surface-macros",JSON.stringify(surfaceMacros))}
  const gridLayouts=readJSON("keypanel-grid-layouts",{deck:{portrait:"auto",landscape:"auto"},apps:{portrait:"auto",landscape:"auto"}});
  const gridPresets={ "2x2":{columns:2,rows:2}, "3x3":{columns:3,rows:3}, "3x5":{columns:3,rows:5}, "4x4":{columns:4,rows:4}, "4x5":{columns:4,rows:5}, "5x5":{columns:5,rows:5} };
  const gridOrientation=()=>window.matchMedia("(orientation: landscape)").matches?"landscape":"portrait";
  function autoGridLayout(kind,element){
    const width=element.clientWidth||window.innerWidth, height=window.innerHeight, landscape=gridOrientation()==="landscape";
    let columns;
    if(landscape)columns=width>=1050?5:width>=760?4:width>=520?3:2;
    else columns=width>=760?5:width>=560?4:width>=380?3:2;
    if(height<390)columns=Math.min(5,columns+1);
    const count=kind==="deck"?macros.length:Math.max(currentApps.length,columns);
    return {columns,rows:Math.max(1,Math.ceil(count/columns))};
  }
  function applyGridLayout(kind){
    const element=kind==="deck"?$("#macro-grid"):$("#apps-grid"),control=$("#"+kind+"-grid-layout");
    if(!element||!control)return;
    const orientation=gridOrientation(),choice=gridLayouts[kind]?.[orientation]||"auto";
    control.value=choice;
    const layout=choice==="auto"?autoGridLayout(kind,element):gridPresets[choice]||autoGridLayout(kind,element);
    element.style.setProperty("--keypanel-grid-columns",String(layout.columns));
    element.style.setProperty("--keypanel-grid-rows",String(layout.rows));
    element.dataset.gridMode=choice;
    element.classList.toggle("auto-grid",choice==="auto");
  }
  function saveGridLayout(kind,value){
    const orientation=gridOrientation();
    if(!gridLayouts[kind]||typeof gridLayouts[kind]!=="object")gridLayouts[kind]={portrait:"auto",landscape:"auto"};
    gridLayouts[kind][orientation]=gridPresets[value]||value==="auto"?value:"auto";
    localStorage.setItem("keypanel-grid-layouts",JSON.stringify(gridLayouts));
    applyGridLayout(kind);
  }
  function applyAllGridLayouts(){applyGridLayout("deck");applyGridLayout("apps")}
  function moveSurfaceMacro(target,from,to){const list=surfaceMacros[target]||[];if(from<0||to<0||from>=list.length||to>=list.length||from===to)return;const [item]=list.splice(from,1);list.splice(to,0,item);persistSurfaceMacros();renderSurfaceMacros(target)}
  function renderSurfaceMacros(target){const host=$("#"+target+"-macros");host.replaceChildren();const editing=target==="mouse"&&mouseMacrosEditMode;host.classList.toggle("editing",!!editing);(surfaceMacros[target]||[]).forEach((m,i)=>{const b=document.createElement("button");b.className="surface-macro "+(m.color||"blue")+" size-"+(m.size||"normal");b.type="button";b.draggable=!!editing;b.dataset.surfaceMacroIndex=String(i);const icon=document.createElement("span"),title=document.createElement("b");icon.textContent=m.icon||"⚡";title.textContent=m.label;b.append(icon,title);if(editing){const controls=document.createElement("span");controls.className="surface-order-controls";const up=document.createElement("span"),down=document.createElement("span");up.textContent="‹";down.textContent="›";up.title="Move earlier";down.title="Move later";up.addEventListener("click",e=>{e.stopPropagation();moveSurfaceMacro(target,i,i-1)});down.addEventListener("click",e=>{e.stopPropagation();moveSurfaceMacro(target,i,i+1)});controls.append(up,down);b.append(controls)}b.addEventListener("click",()=>editing?openMacro(i,target):runMacro(m));b.addEventListener("contextmenu",e=>{e.preventDefault();openMacro(i,target)});b.addEventListener("dragstart",e=>{if(!editing){e.preventDefault();return}e.dataTransfer.setData("text/plain",String(i))});b.addEventListener("dragover",e=>{if(editing)e.preventDefault()});b.addEventListener("drop",e=>{if(!editing)return;e.preventDefault();moveSurfaceMacro(target,Number(e.dataTransfer.getData("text/plain")),i)});host.append(b)});if(!surfaceMacros[target]?.length){const hint=document.createElement("span");hint.className="surface-empty";hint.textContent="Add a shortcut or macro for quick access.";host.append(hint)}}
  function moveMacro(from,to){if(from<0||to<0||from>=macros.length||to>=macros.length||from===to)return;const [item]=macros.splice(from,1);macros.splice(to,0,item);persistMacros();renderMacros()}
  function renderMacros(){const g=$("#macro-grid");g.replaceChildren();g.classList.toggle("editing",editMode);macros.forEach((m,i)=>{const b=document.createElement("button");b.className="macro-card "+m.color;b.type="button";b.dataset.macroIndex=String(i);const icon=document.createElement("span");icon.className="tile-icon";icon.textContent=m.action==="app.launch"?applicationIcon(m.app||m.label):m.icon;const title=document.createElement("b");title.textContent=m.label;const sub=document.createElement("small");sub.textContent=editMode?"Tap to edit · use arrows to arrange":(m.sub||m.command||"Custom action");b.append(icon,title,sub);if(editMode){const controls=document.createElement("span");controls.className="macro-order-controls";const up=document.createElement("span");up.textContent="▲";up.title="Move left / up";const down=document.createElement("span");down.textContent="▼";down.title="Move right / down";up.addEventListener("click",e=>{e.stopPropagation();moveMacro(i,i-1)});down.addEventListener("click",e=>{e.stopPropagation();moveMacro(i,i+1)});controls.append(up,down);b.append(controls)}b.addEventListener("click",()=>editMode?openMacro(i):runMacro(m));b.addEventListener("contextmenu",e=>{e.preventDefault();openMacro(i)});b.draggable=editMode;b.addEventListener("dragstart",e=>{if(!editMode){e.preventDefault();return}e.dataTransfer.setData("text/plain",String(i));e.dataTransfer.effectAllowed="move"});b.addEventListener("dragover",e=>{if(editMode)e.preventDefault()});b.addEventListener("drop",e=>{if(!editMode)return;e.preventDefault();moveMacro(Number(e.dataTransfer.getData("text/plain")),i)});g.append(b)});$("#deck-count").textContent=macros.length+" ACTIONS";applyGridLayout("deck")}
  function runMacro(m){
    let sent=false;
    if(m.action==="media")sent=send({type:"media",action:m.media});
    else if(m.action==="app.launch"){
      const app=String(m.app||"").toLowerCase();
      const direct=["notepad","calculator","paint","settings","terminal"];
      if(direct.includes(app))sent=send({type:"app.launch",app});
      else{
        const aliases=app==="obs"?["obs","streamlabs"]:app==="code"?["visual studio code","vs code","code"]: [app];
        const match=currentApps.find(item=>aliases.some(alias=>(item.name||"").toLowerCase().includes(alias)));
        if(match)sent=send({type:"app.open",id:match.id});
        else{requestApps();notify("Could not find "+(m.app||"the app")+" in the Windows Start Menu. Refresh Installed Apps and check that it is installed.");}
      }
    }
    else if(m.action==="pc.lock")sent=send({type:"pc.lock"});
    else if(m.action==="pc.explorer")sent=send({type:"pc.explorer"});
    else if(m.action==="pc.taskManager")sent=send({type:"pc.taskManager"});
    else if(m.action==="hotkey")sent=send({type:"hotkey",combo:m.command});
    if(sent)logCommand("Sent "+m.label+" to Windows");
    else if(socket&&socket.readyState===WebSocket.OPEN&&paired)logCommand("Could not send "+m.label);
  }
  function openMacro(i=-1,target="deck"){macroTarget=target;editIndex=i;const list=target==="deck"?macros:(surfaceMacros[target]||[]);const m=i<0?{label:"",icon:"⚡",color:"cyan",action:"hotkey",command:""}:list[i];if(!m)return;$("#macro-modal-title").textContent=i<0?"Add macro":target==="deck"?"Edit Control Space macro":`Edit ${target==="numpad"?"numpad":"mousepad"} macro`;$("#macro-label").value=m.label;$("#macro-icon").value=m.icon;$("#macro-color").value=m.color;$("#macro-size").value=m.size||"normal";$("#macro-type").value=m.action==="media"?"media":m.action==="app.launch"?"app":m.action==="pc.lock"?"lock":m.action==="pc.explorer"?"explorer":m.action==="pc.taskManager"?"taskManager":"hotkey";$("#macro-command").value=m.command||m.media||m.app||"";$("#macro-delete").style.display=i<0?"none":"block";$("#macro-modal").classList.add("open")}
  function notify(message){const el=$("#toast");el.textContent=message;el.classList.add("show");clearTimeout(toastTimer);toastTimer=setTimeout(()=>el.classList.remove("show"),2400)}
  function setConnected(value,host=""){
    paired=value;$("#connection-pill").classList.toggle("online",value);$("#connection-text").textContent=value?"Connected":"Disconnected";
    $("#side-dot").classList.toggle("online",value);$("#side-host").textContent=value?host:"No PC connected";$("#side-state").textContent=value?"Windows Companion online":"Pair a Windows device";$("#mini-host").textContent=value?host:"Not paired";
    $("#system-host").textContent=value?host:"No device connected";$("#system-status").textContent=value?"Connected · receiving system telemetry":"Pair your Windows Companion to receive live system information.";
  }
  let commandSequence=0;
  const pendingCommands=new Map();
  const acknowledgedCommandTypes=new Set(["key.tap","mouse.click","mouse.scroll","media","hotkey","app.launch","app.open","pc.lock","pc.taskManager","pc.explorer"]);
  function send(data){
    if(!socket || socket.readyState!==WebSocket.OPEN || !paired){notify("Connect to your Windows PC first.");return false}
    const track=acknowledgedCommandTypes.has(data.type)||(data.type==="mouse.move"&&data.diagnostic===true);
    const requestId=track?"kp-"+(++commandSequence):null;
    const payload=requestId?{...data,requestId}:data;
    try{
      socket.send(JSON.stringify(payload));
      if(requestId){
        const timer=setTimeout(()=>{
          if(!pendingCommands.has(requestId))return;
          const pending=pendingCommands.get(requestId);pendingCommands.delete(requestId);
          logCommand("No Windows acknowledgement for "+pending.type+". The active Companion may be outdated or the command handler may not be running.");
          notify("Windows did not acknowledge "+pending.type+". Check the Companion instance.");
        },2500);
        pendingCommands.set(requestId,{type:data.type,timer});
        logCommand("Sent "+data.type+" · waiting for Windows");
      }
      return true;
    }catch(error){if(requestId)pendingCommands.delete(requestId);notify("Could not send command: "+(error?.message||"connection error"));return false}
  }
  function handleCommandReply(msg){
    const requestId=msg.requestId;
    if(requestId&&pendingCommands.has(requestId)){
      const pending=pendingCommands.get(requestId);clearTimeout(pending.timer);pendingCommands.delete(requestId);
      if(msg.type==="ok")logCommand("Windows accepted "+pending.type+(msg.message?": "+msg.message:""));
      else logCommand(pending.type+" failed: "+(msg.message||"Windows rejected it"));
    }else if(msg.type==="error")logCommand("Windows command failed: "+(msg.message||"Unknown error"));
    if(msg.type==="error")notify(msg.message||"Command failed.");
  }
  function stopKeepAlive(){if(keepAliveTimer){clearInterval(keepAliveTimer);keepAliveTimer=null}}
  function startKeepAlive(){stopKeepAlive();keepAliveTimer=setInterval(()=>{if(document.visibilityState==="visible"&&paired)send({type:"ping"})},20000)}
  function scheduleReconnect(){
    if(manualDisconnect||!connectionConfig||reconnectTimer)return;
    const delay=Math.min(30000,1000*Math.pow(2,Math.min(reconnectAttempts++,5)));
    $("#connection-text").textContent="Reconnecting…";
    reconnectTimer=setTimeout(()=>{reconnectTimer=null;openSocket(true)},delay);
  }
  function openSocket(isRetry=false){
    if(!connectionConfig)return;
    // An HTTPS-installed PWA cannot open this Companion's current insecure ws:// endpoint.
    // Fail clearly instead of entering a silent reconnect loop; remove this guard with WSS support.
    if(location.protocol==="https:" && !packagedAndroid){
      $("#modal-note").textContent="KeyPanel is installed from HTTPS, but this Windows Companion currently uses ws://. Chrome blocks insecure WebSockets from HTTPS pages. Authenticated WSS support is required before this installed copy can control your PC.";
      return;
    }
    if(socket&&socket.readyState!==WebSocket.CLOSED&&socket.readyState!==WebSocket.CLOSING){try{socket.close()}catch{}}
    const {host,pin,port}=connectionConfig;
    authenticated=false;setConnected(false);
    try{socket=new WebSocket("ws://"+host+":"+port+"/keypanel/")}catch(e){if(!isRetry)$("#modal-note").textContent="Invalid address or browser connection error.";scheduleReconnect();return}
    const current=socket;
    current.onopen=()=>{if(socket===current)current.send(JSON.stringify({type:"auth",pin}))};
    current.onmessage=(event)=>{
      let msg;try{msg=JSON.parse(event.data)}catch{return}
      if(msg.type==="auth.ok"){authenticated=true;reconnectAttempts=0;setConnected(true,host);startKeepAlive();$("#settings-modal").classList.remove("open");$("#modal-note").textContent="Connected.";if(!isRetry)notify("KeyPanel connected to "+host);requestMonitor();requestApps();send({type:"media.get"});syncStandbyLibrary().catch(err=>notify("Shared standby library unavailable: "+err.message))}
      else if(msg.type==="server.info"){logCommand("Web App "+WEB_BUILD_ID+" ↔ Companion "+msg.buildId+" · PID "+msg.processId+" · Windows session "+msg.sessionId);$("#dashboard-connection").textContent="Paired · "+WEB_BUILD_ID+" ↔ "+msg.buildId+" · session "+msg.sessionId}
      else if(msg.type==="auth.error"){authenticated=false;manualDisconnect=true;setConnected(false);stopKeepAlive();$("#modal-note").textContent="Pairing failed. Check the PIN and try again.";notify("Incorrect pairing PIN.");current.close()}
      else if(msg.type==="monitor")updateMonitor(msg);
      else if(msg.type==="media.state")updateMediaState(msg);
      else if(msg.type==="media.visualizer"){drawSpectrum(msg.bands||[]);drawEqualizer(msg.bands||[]);}
      else if(msg.type==="app.list")renderApps(msg.apps||[]);
      else if(msg.type==="ok"||msg.type==="error")handleCommandReply(msg);
    };
    current.onerror=()=>{if(socket===current){setConnected(false);if($("#settings-modal").classList.contains("open"))$("#modal-note").textContent="Cannot reach "+host+":"+port+". Check Companion, Windows receiver, shared Wi-Fi, and Private-network firewall access for TCP 8765."}};
    current.onclose=()=>{if(socket!==current)return;authenticated=false;stopKeepAlive();setConnected(false);if($("#settings-modal").classList.contains("open"))$("#modal-note").textContent="Connection lost. Reconnecting automatically…";scheduleReconnect()};
  }
  function connect(){
    const host=$("#pc-address").value.trim(),pin=$("#pc-pin").value.trim(),port=$("#pc-port").value.trim()||"8765";
    if(!host||!/^[0-9]{6}$/.test(pin)){notify("Enter the PC IPv4 address and six-digit PIN.");return}
    if((packagedAndroid || !["localhost","127.0.0.1"].includes(window.location.hostname)) && /^(localhost|127\.0\.0\.1)$/i.test(host)){notify("On your phone, localhost points to the phone. Enter your Windows PC IPv4 address.");$("#modal-note").textContent="Find the PC IPv4 address with ipconfig on Windows, then enter that address here.";return}
    manualDisconnect=false;reconnectAttempts=0;connectionConfig={host,pin,port};
    localStorage.setItem("keypanel-web-settings",JSON.stringify({host,port}));
    if($("#remember-pin").checked) localStorage.setItem("keypanel-remembered-pin",pin); else localStorage.removeItem("keypanel-remembered-pin");
    if(reconnectTimer){clearTimeout(reconnectTimer);reconnectTimer=null}
    $("#modal-note").textContent="Connecting to "+host+"…";openSocket(false);
  }
  // Restore the last explicitly remembered pairing and retry while the Companion starts.
  if(rememberedPin&&settings.host){connectionConfig={host:settings.host,pin:rememberedPin,port:settings.port||"8765"};manualDisconnect=false;$("#modal-note").textContent="Remembered PC found. Connecting automatically…";setTimeout(()=>openSocket(true),450)}
  document.addEventListener("visibilitychange",()=>{if(document.visibilityState==="visible"&&connectionConfig&&!paired){if(reconnectTimer){clearTimeout(reconnectTimer);reconnectTimer=null}openSocket(true)}else if(document.visibilityState==="visible"&&paired)send({type:"ping"})});

  const iconOnlyPrefs=readJSON("keypanel-icons-only",{deck:false,apps:false});
  function applyIconOnly(kind){const grid=$("#"+(kind==="deck"?"macro-grid":"apps-grid"));const button=$("#"+kind+"-icons-only");const enabled=!!iconOnlyPrefs[kind];grid?.classList.toggle("icons-only",enabled);if(button){button.setAttribute("aria-pressed",String(enabled));button.querySelector("span").textContent=enabled?"Show labels":"Icons only"}}
  ["deck","apps"].forEach(kind=>{applyIconOnly(kind);$("#"+kind+"-icons-only").addEventListener("click",()=>{iconOnlyPrefs[kind]=!iconOnlyPrefs[kind];localStorage.setItem("keypanel-icons-only",JSON.stringify(iconOnlyPrefs));applyIconOnly(kind)})});

  function requestMonitor(){send({type:"monitor.get"})}

  function applicationIcon(name){
    const n=String(name||"").toLowerCase();
    const rules=[
      [/firefox|mozilla/,"🦊"],[/chrome|chromium/,"🌐"],[/edge/,"🌊"],[/brave/,"🦁"],[/opera/,"🔴"],
      [/command prompt|cmd[.]exe|^cmd$/," >_ "],[/powershell|terminal|windows terminal/," >_ "],
      [/visual studio code|vscode|^code$/,"</>"],[/visual studio/,"VS"],[/photoshop/,"Ps"],[/illustrator/,"Ai"],
      [/premiere/,"Pr"],[/after effects/,"Ae"],[/lightroom/,"Lr"],[/gimp/,"G"],[/krita/,"K"],
      [/inkscape/,"In"],[/paint[.]net/,"Pd"],[/paint/,"🎨"],[/notepad[+][+]/,"N++"],[/notepad/,"▤"],
      [/calculator/,"⌗"],[/explorer|file manager/,"📁"],[/task manager/,"▥"],[/spotify/,"♫"],
      [/discord/,"◉"],[/steam/,"♨"],[/obs/,"◉"],[/vlc/,"▶"],[/word/,"W"],[/excel/,"X"],[/powerpoint/,"P"],
      [/outlook/,"✉"],[/onenote/,"N"],[/teams/,"T"],[/zoom/,"Z"],[/blender/,"B"],[/figma/,"F"]
    ];
    return rules.find(([pattern])=>pattern.test(n))?.[1]||String(name||"App").trim().slice(0,2).toUpperCase()||"APP";
  }

  function requestApps(){if(send({type:"app.list"}))$("#apps-status").textContent="Scanning Start Menu shortcuts…";}
  function renderApps(apps){
    currentApps=apps.slice();const ordered=appOrder.map(id=>apps.find(a=>a.id===id)).filter(Boolean);
    apps.forEach(a=>{if(!ordered.some(x=>x.id===a.id))ordered.push(a)});appOrder=ordered.map(a=>a.id);
    const query=($("#apps-search")?.value||"").trim().toLowerCase();
    const allowed=Array.isArray(appProfiles[activeAppProfile])?new Set(appProfiles[activeAppProfile]):null;
    const visible=ordered.filter(app=>(!allowed||allowed.has(app.id))&&(!query||String(appEdits[app.id]?.name||app.name||"").toLowerCase().includes(query)));
    const grid=$("#apps-grid");grid.replaceChildren();
    visible.forEach((app,i)=>{const edit=appEdits[app.id]||{},card=document.createElement("button");card.className="macro-card "+(edit.color||["blue","violet","cyan","amber","pink","green"][i%6]);card.type="button";card.draggable=appsEditMode;card.dataset.appId=app.id;
      const icon=document.createElement("span");icon.className="tile-icon";icon.textContent=edit.icon||applicationIcon(edit.name||app.name);const title=document.createElement("b");title.textContent=edit.name||app.name;const hint=document.createElement("small");hint.textContent=appsEditMode?"Tap to edit · drag to arrange":"Launch on Windows";card.append(icon,title,hint);
      card.addEventListener("click",()=>appsEditMode?openAppEdit(app):send({type:"app.open",id:app.id}));
      card.addEventListener("dragstart",e=>{if(!appsEditMode){e.preventDefault();return}e.dataTransfer.setData("text/plain",app.id)});
      card.addEventListener("dragover",e=>{if(appsEditMode)e.preventDefault()});
      card.addEventListener("drop",e=>{if(!appsEditMode)return;e.preventDefault();const from=e.dataTransfer.getData("text/plain"),to=app.id,a=appOrder.indexOf(from),b=appOrder.indexOf(to);if(a<0||b<0||a===b)return;appOrder.splice(a,1);appOrder.splice(b,0,from);localStorage.setItem("keypanel-app-order",JSON.stringify(appOrder));renderApps(currentApps)});
      grid.append(card);
    });
    $("#apps-status").textContent=ordered.length?visible.length+" apps shown · "+(activeAppProfile==="All apps"?"All apps":activeAppProfile)+(query?" · search: "+query:""):"No Start Menu shortcuts were found on this PC.";applyGridLayout("apps");
  }
  function refreshAppProfileSelect(){const select=$("#app-profile-select");if(!select)return;select.replaceChildren();const all=document.createElement("option");all.value="All apps";all.textContent="All apps";select.append(all);Object.keys(appProfiles).sort((a,b)=>a.localeCompare(b)).forEach(name=>{const option=document.createElement("option");option.value=name;option.textContent=name;select.append(option)});if(!Object.hasOwn(appProfiles,activeAppProfile))activeAppProfile="All apps";select.value=activeAppProfile;localStorage.setItem("keypanel-active-app-profile",activeAppProfile)}
  function openAppProfileEditor(){const editing=activeAppProfile!=="All apps"&&Array.isArray(appProfiles[activeAppProfile]);$("#app-profile-name").value=editing?activeAppProfile:"";const selected=new Set(editing?appProfiles[activeAppProfile]:[]),host=$("#app-profile-app-list");host.replaceChildren();currentApps.slice().sort((a,b)=>a.name.localeCompare(b.name)).forEach(app=>{const label=document.createElement("label");label.className="app-profile-choice";const check=document.createElement("input");check.type="checkbox";check.value=app.id;check.checked=selected.has(app.id);const name=document.createElement("span");name.textContent=app.name;label.append(check,name);host.append(label)});$("#app-profile-modal").dataset.editing=editing?"true":"false";$("#app-profile-delete").hidden=!editing;$("#app-profile-modal").classList.add("open")}
  function saveAppProfile(){const name=$("#app-profile-name").value.trim();if(!name||name==="All apps"){notify("Enter a profile name other than All apps.");return}const selected=$("#app-profile-app-list input:checked").map(input=>input.value);appProfiles[name]=selected;activeAppProfile=name;localStorage.setItem("keypanel-app-profiles",JSON.stringify(appProfiles));refreshAppProfileSelect();$("#app-profile-modal").classList.remove("open");renderApps(currentApps);notify(name+" app profile saved with "+selected.length+" apps.")}
  function openAppEdit(app){const edit=appEdits[app.id]||{};$("#app-edit-name").value=edit.name||app.name;$("#app-edit-icon").value=edit.icon||"▣";$("#app-edit-modal").dataset.appId=app.id;$("#app-edit-modal").classList.add("open")}
  function updateMonitor(m){
    const cpu=Number.isFinite(m.cpu)?Math.max(0,Math.min(100,m.cpu)):0;
    const ram=m.ramTotalMb?Math.round(m.ramUsedMb/m.ramTotalMb*100):0;
    $("#cpu-value").innerHTML=(m.cpu==null?"—":cpu.toFixed(0))+"<em>%</em>";$("#cpu-bar").style.width=cpu+"%";
    $("#ram-value").innerHTML=ram+"<em>%</em>";$("#ram-bar").style.width=ram+"%";
    const mb=v=>v==null?"—":(v>=1024?(v/1024).toFixed(1)+" GB":Math.round(v)+" MB");
    $("#ram-detail").textContent=mb(m.ramUsedMb)+" used of "+mb(m.ramTotalMb);
    $("#ram-load").textContent=(m.ramLoad??ram)+"%";$("#ram-used").textContent=mb(m.ramUsedMb);$("#ram-free").textContent=mb(m.ramFreeMb);
    $("#mini-cpu").innerHTML=(m.cpu==null?"—":cpu.toFixed(0))+"<em>%</em>";$("#mini-cpu-bar").style.width=cpu+"%";
    $("#mini-ram").innerHTML=ram+"<em>%</em>";$("#mini-ram-bar").style.width=ram+"%";
    const gpuPct=m.gpuCorePercent;$("#gpu-core").innerHTML=(gpuPct==null?"—":Number(gpuPct).toFixed(0))+"<em>%</em>";$("#gpu-core-bar").style.width=(gpuPct==null?0:Math.max(0,Math.min(100,gpuPct)))+"%";
    $("#gpu-name").textContent=m.gpuName||"GPU name unavailable";
    $("#gpu-clock").textContent=m.gpuCoreSpeedMhz==null?"Not exposed by driver":m.gpuCoreSpeedMhz+" MHz";
    $("#gpu-temp").textContent=m.gpuTemperatureC==null?"Not exposed by driver":m.gpuTemperatureC+" °C";
    const vramPct=m.gpuVramPercent;$("#gpu-vram").innerHTML=(vramPct==null?"—":Number(vramPct).toFixed(0))+"<em>%</em>";$("#gpu-vram-bar").style.width=(vramPct==null?0:Math.max(0,Math.min(100,vramPct)))+"%";
    $("#gpu-vram-detail").textContent=m.gpuVramUsedMb==null?"VRAM data unavailable":mb(m.gpuVramUsedMb)+" used of "+mb(m.gpuVramTotalMb);
    const net=m.network||[];const pick=kind=>net.find(n=>n.kind===kind);
    for(const [kind,prefix] of [["Ethernet","eth"],["Wi-Fi","wifi"]]){const n=pick(kind);$("#"+prefix+"-down").textContent=n?.downloadMbps==null?"—":Number(n.downloadMbps).toFixed(2);$("#"+prefix+"-up").textContent=n?.uploadMbps==null?"—":Number(n.uploadMbps).toFixed(2)}
    const batteries=m.peripheralBatteries||[];
    const batteryTiles=$("#battery-tiles"); batteryTiles.replaceChildren();
    const allBatteries=[{name:m.laptopBattery?.name||"Laptop battery",levelPercent:m.laptopBattery?.levelPercent,status:m.laptopBattery?.status||"Not reported"},...batteries];
    allBatteries.forEach((device,index)=>{
      const tile=document.createElement("div"),title=document.createElement("b"),level=document.createElement("strong");
      title.textContent=(device.name||device.id||("Battery device "+(index+1))).replace(/\\s+/g," ").trim();
      level.textContent=device.levelPercent==null?"Level unavailable":device.levelPercent+"%";
      tile.append(title,level);
      if(device.status){const status=document.createElement("small");status.textContent=device.status;tile.append(status)}
      batteryTiles.append(tile);
    });
    $("#battery-note").textContent="Laptop battery uses Windows power status. Wireless peripherals appear when their firmware and Windows driver expose a battery percentage.";
    const idle=Math.max(0,Number(m.pcIdleSeconds)||0);
    $("#pc-idle").textContent=idle<60?Math.floor(idle)+" sec":Math.floor(idle/60)+" min "+Math.floor(idle%60)+" sec";
    $("#pc-idle-bar").style.width=Math.min(100,idle/300*100)+"%";
    if($("#standby-pc-idle").checked && idle>=Number($("#standby-pc-idle-delay").value||120) && !$("#standby-screen").classList.contains("show")) showStandby();
    if(m.host){$("#mini-host").textContent=m.host;$("#system-host").textContent=m.host}
    $("#dashboard-host").textContent=m.host||"Windows PC";$("#dashboard-connection").textContent="Paired · Live telemetry (PIN-authenticated WS)";$("#dashboard-live-dot").classList.add("online");$("#dashboard-cpu").textContent=m.cpu==null?"—":Math.round(cpu)+"%";$("#dashboard-ram").textContent=ram+"%";$("#dashboard-peripherals").textContent=allBatteries.length;$("#dashboard-network").textContent=net.filter(n=>n.downloadMbps!=null||n.uploadMbps!=null).length;
  }
  function updateMediaState(m){
    const title=(m.title||"").trim(),artist=(m.artist||"").trim(),album=(m.album||"").trim();
    const playing=m.playbackStatus==="Playing";mediaIsPlaying=playing;if(!playing)resetIdle();
    $("#track-title").textContent=title||"Nothing playing";
    $("#track-artist").textContent=artist||(title?"Unknown artist":"Start music on your PC to see track details here.");
    $("#track-album").textContent=album;
    $("#media-source").textContent=m.source||"WINDOWS MEDIA SESSION";
    $("#visualizer-status").textContent=playing?"Capturing PC audio output":(title?"Playback paused":"Waiting for playback");
    const playButton=$(".player-controls .play");if(playButton)playButton.textContent=playing?"Ⅱ":"▶";
  }
  let mediaPollTimer=null,visualizerPollTimer=null,mediaIsPlaying=false,pomodoroRemaining=1500,pomodoroRunning=false,pomodoroTick=null;
  const animationDbName="keypanel-animation-library";
  function openAnimationDb(){return new Promise((resolve,reject)=>{const req=indexedDB.open(animationDbName,1);req.onupgradeneeded=()=>{if(!req.result.objectStoreNames.contains("animations"))req.result.createObjectStore("animations",{keyPath:"id"})};req.onsuccess=()=>resolve(req.result);req.onerror=()=>reject(req.error)})}
  async function animationStore(mode,operation){const db=await openAnimationDb();return new Promise((resolve,reject)=>{const tx=db.transaction("animations",mode),store=tx.objectStore("animations"),request=operation(store);request.onsuccess=()=>resolve(request.result);request.onerror=()=>reject(request.error);tx.oncomplete=()=>db.close();tx.onerror=()=>reject(tx.error)})}
  function standbyApiBase(){const host=connectionConfig?.host||$("#pc-address").value.trim();if(!host)throw new Error("Connect to your Windows Companion first.");return "http://"+host+":18080/api/standby"}
  async function standbyApi(path,options={}){if(!connectionConfig)throw new Error("Pair with your Windows Companion first.");const response=await fetch(standbyApiBase()+path,{...options,headers:{"X-KeyPanel-PIN":connectionConfig.pin,...(options.headers||{})}});if(!response.ok)throw new Error("Standby library request failed ("+response.status+").");const type=response.headers.get("content-type")||"";return type.includes("application/json")?response.json():response.blob()}
  async function renderAnimationLibrary(){const host=$("#animation-list");if(!host)return;try{const items=await animationStore("readonly",s=>s.getAll());host.replaceChildren();if(!items.length){host.innerHTML='<span class="library-empty">No shared animations yet. Pair with your PC to upload one.</span>';return}items.sort((a,b)=>b.added-a.added).forEach(item=>{const row=document.createElement("div"),name=document.createElement("span"),use=document.createElement("button"),remove=document.createElement("button");name.textContent=item.name;use.textContent="Use";remove.textContent="×";use.addEventListener("click",()=>applyLibraryAnimation(item.id));remove.addEventListener("click",async()=>{try{await standbyApi("/item/"+encodeURIComponent(item.id),{method:"DELETE"});await animationStore("readwrite",s=>s.delete(item.id));if(localStorage.getItem("keypanel-standby-selected-id")===item.id){localStorage.removeItem("keypanel-standby-selected-id");$("#standby-screen").style.backgroundImage="";$("#standby-image").removeAttribute("src");$("#standby-image").style.display="none";$("#standby-video").pause();$("#standby-video").removeAttribute("src");$("#standby-video").load()}await renderAnimationLibrary();notify("Animation removed from the shared library.")}catch(err){notify(err.message)}});row.className="animation-entry";row.append(name,use,remove);host.append(row)})}catch{host.textContent="Local animation cache is unavailable in this browser."}}
  let activeStandbyObjectUrl=null;
  async function applyLibraryAnimation(id,saveSelection=true,announce=true){const item=await animationStore("readonly",s=>s.get(id));if(!item)return;if(saveSelection&&paired){await standbyApi("/selection",{method:"PUT",headers:{"Content-Type":"application/json"},body:JSON.stringify({id})})}if(activeStandbyObjectUrl)URL.revokeObjectURL(activeStandbyObjectUrl);activeStandbyObjectUrl=URL.createObjectURL(item.blob);const video=$("#standby-video"),image=$("#standby-image");video.pause();video.removeAttribute("src");video.load();image.removeAttribute("src");image.style.display="none";if(item.type==="video/mp4"){video.src=activeStandbyObjectUrl;video.style.display="block";video.load();}else{video.style.display="none";image.src=activeStandbyObjectUrl;image.style.display="block";}$("#standby-mode").value="media";localStorage.setItem("keypanel-standby-mode","media");localStorage.setItem("keypanel-standby-selected-id",id);updateStandbyStudioPreview();if(announce)notify("Standby screen selected: "+item.name)}
  async function uploadStandbyFile(file){if(!file)return;if(!/^(image\/(gif|webp|png|jpeg)|video\/mp4)$/.test(file.type)||file.size>12*1024*1024){notify("Choose a GIF, WebP, PNG, JPG or MP4 up to 12 MB.");return}try{const uploaded=await standbyApi("/upload?name="+encodeURIComponent(file.name),{method:"POST",headers:{"Content-Type":file.type},body:file});await standbyApi("/selection",{method:"PUT",headers:{"Content-Type":"application/json"},body:JSON.stringify({id:uploaded.id})});await syncStandbyLibrary();await renderAnimationLibrary();notify("Standby media uploaded and selected in the shared KeyPanel library.")}catch(err){notify(err.message+" Make sure the Companion is paired and reachable.")}}
  async function syncStandbyLibrary(){if(!paired||!connectionConfig)return;const data=await standbyApi("/library");const ids=new Set((data.items||[]).map(x=>x.id));for(const meta of data.items||[]){const blob=await standbyApi("/item/"+encodeURIComponent(meta.id));await animationStore("readwrite",s=>s.put({...meta,blob}))}const cached=await animationStore("readonly",s=>s.getAll());for(const item of cached)if(!ids.has(item.id))await animationStore("readwrite",s=>s.delete(item.id));await renderAnimationLibrary();if(data.selectedId&&ids.has(data.selectedId)){localStorage.setItem("keypanel-standby-selected-id",data.selectedId);if((localStorage.getItem("keypanel-standby-mode")||"clock")==="media")await applyLibraryAnimation(data.selectedId,false,false)}else{localStorage.removeItem("keypanel-standby-selected-id");if((localStorage.getItem("keypanel-standby-mode")||"clock")==="media"){const image=$("#standby-image"),video=$("#standby-video");image.removeAttribute("src");image.style.display="none";video.pause();video.removeAttribute("src");video.style.display="none";video.load()}}}
  async function restoreCachedStandbySelection(){const id=localStorage.getItem("keypanel-standby-selected-id");if(id&&(localStorage.getItem("keypanel-standby-mode")||"clock")==="media")await applyLibraryAnimation(id,false,false)}
  $("#animation-upload").addEventListener("change",async e=>{const file=e.target.files?.[0];e.target.value="";await uploadStandbyFile(file)});
  $("#standby-file").addEventListener("change",async e=>{const file=e.target.files?.[0];e.target.value="";await uploadStandbyFile(file)});
  renderAnimationLibrary();restoreCachedStandbySelection().catch(()=>{});updateStandbyStudioPreview();
  $("#visualizer-style").addEventListener("change",e=>{localStorage.setItem("keypanel-visualizer-style",e.target.value)});
  const savedVisualizer=localStorage.getItem("keypanel-visualizer-style")||"winamp";$("#visualizer-style").value=[...$("#visualizer-style").options].some(o=>o.value===savedVisualizer)?savedVisualizer:"winamp";$("#visualizer-style").dispatchEvent(new Event("change"));updatePomodoro();
  function startMediaPolling(){
    if(mediaPollTimer)clearInterval(mediaPollTimer);
    if(visualizerPollTimer)clearInterval(visualizerPollTimer);
    send({type:"media.get"});
    mediaPollTimer=setInterval(()=>{if(paired&&document.visibilityState==="visible")send({type:"media.get"})},2000);
    visualizerPollTimer=setInterval(()=>{if(paired&&document.visibilityState==="visible")send({type:"media.visualizer.get"})},120);
  }
  function resizeVisualizerCanvas(){const canvas=$("#visualizer-canvas");if(!canvas)return;const rect=canvas.getBoundingClientRect();if(!rect.width||!rect.height)return;const dpr=Math.min(3,Math.max(1,window.devicePixelRatio||1));const width=Math.round(rect.width*dpr),height=Math.round(rect.height*dpr);if(canvas.width!==width||canvas.height!==height){canvas.width=width;canvas.height=height}}
  function drawSpectrum(values){
    lastVisualizerValues=Array.isArray(values)?values:[];
    const canvas=$("#visualizer-canvas");if(!canvas)return;resizeVisualizerCanvas();
    const ctx=canvas.getContext("2d"),w=canvas.width,h=canvas.height,bands=Array.from({length:32},(_,i)=>Math.max(0,Math.min(1,Number(values[i])||0))),mode=$("#visualizer-style").value;
    ctx.clearRect(0,0,w,h);ctx.fillStyle="#07101e";ctx.fillRect(0,0,w,h);
    if(mode==="pomodoro"){drawPomodoro(ctx,w,h);return;}
    const gradient=(x,y,height)=>{const g=ctx.createLinearGradient(x,y-height,x,y);g.addColorStop(0,"#a8f1ff");g.addColorStop(.48,"#258fff");g.addColorStop(1,"#8058ed");return g};
    const t=Date.now()/1000;
    if(mode==="particles"){for(let i=0;i<110;i++){const x=((i*97.31+t*(12+(i%7)*4))%(w+40))-20,y=(i*53.7+Math.sin(t*.7+i)*h*.12)%h,r=1+(i%4)*.65;ctx.beginPath();ctx.arc(x,y,r+bands[i%32]*9,0,Math.PI*2);ctx.fillStyle=i%3===0?"#b5f5ff":"#529dff";ctx.globalAlpha=.22+bands[i%32]*.7;ctx.shadowBlur=12;ctx.shadowColor=ctx.fillStyle;ctx.fill()}ctx.globalAlpha=1;ctx.shadowBlur=0;return}
    if(mode==="plasma"){const g=ctx.createLinearGradient(0,0,w,h);g.addColorStop(0,"#07152c");g.addColorStop(.25,"#123c67");g.addColorStop(.5,"#44236f");g.addColorStop(.75,"#075b65");g.addColorStop(1,"#07152c");ctx.fillStyle=g;ctx.fillRect(0,0,w,h);ctx.globalCompositeOperation="screen";for(let i=0;i<7;i++){const x=w*(.5+.38*Math.sin(t*.32+i*1.7)),y=h*(.5+.42*Math.cos(t*.27+i*2.1)),r=Math.min(w,h)*(.12+bands[i*4]*.23);const glow=ctx.createRadialGradient(x,y,0,x,y,r);glow.addColorStop(0,"#6beaff55");glow.addColorStop(1,"#6beaff00");ctx.fillStyle=glow;ctx.fillRect(x-r,y-r,r*2,r*2)}ctx.globalCompositeOperation="source-over";return}
    if(mode==="tunnel"){const cx=w/2,cy=h/2;for(let i=0;i<24;i++){const z=((i/24+t*.22)%1),r=(1-z)*Math.min(w,h)*.72+8;ctx.beginPath();ctx.ellipse(cx,cy,r,r*.58,0,0,Math.PI*2);ctx.strokeStyle=i%2?"#397dff":"#68e8ff";ctx.globalAlpha=.12+(.6-z)*.6;ctx.lineWidth=2+bands[i%32]*5;ctx.stroke()}ctx.globalAlpha=1;return}
    if(mode==="scope"||mode==="wave"){
      ctx.beginPath();ctx.lineWidth=mode==="scope"?3:2;ctx.strokeStyle="#62caff";ctx.shadowColor="#258fff";ctx.shadowBlur=12;
      for(let i=0;i<bands.length;i++){const x=i/(bands.length-1)*w,y=h/2-(bands[i]-.25)*h*.85;if(i===0)ctx.moveTo(x,y);else ctx.lineTo(x,y)}ctx.stroke();ctx.shadowBlur=0;
      if(mode==="wave"){for(let i=0;i<bands.length;i++){const x=i/(bands.length-1)*w,y=h/2-(bands[i]-.25)*h*.85;ctx.fillStyle="#a5eaff";ctx.beginPath();ctx.arc(x,y,2.4,0,Math.PI*2);ctx.fill()}}
      return;
    }
    if(mode==="radial"){
      const cx=w/2,cy=h/2,r=Math.min(w,h)*.17;ctx.strokeStyle="#2c527e";ctx.lineWidth=1;ctx.beginPath();ctx.arc(cx,cy,r,0,Math.PI*2);ctx.stroke();
      for(let i=0;i<bands.length;i++){const a=i/bands.length*Math.PI*2-Math.PI/2,len=10+bands[i]*Math.min(w,h)*.36,x1=cx+Math.cos(a)*r,y1=cy+Math.sin(a)*r,x2=cx+Math.cos(a)*(r+len),y2=cy+Math.sin(a)*(r+len);ctx.strokeStyle="#58caff";ctx.lineWidth=Math.max(3,w/360);ctx.beginPath();ctx.moveTo(x1,y1);ctx.lineTo(x2,y2);ctx.stroke()}return;
    }
    const gap=mode==="blocks"?5:4,bw=(w-gap*31)/32;
    for(let i=0;i<32;i++){const level=bands[i],bar=Math.max(3,level*(h-18)),x=i*(bw+gap);ctx.fillStyle=gradient(x,h,bar);
      if(mode==="mirror"){ctx.fillRect(x,(h-bar)/2,bw,bar/2);ctx.fillRect(x,h/2,bw,bar/2)}
      else if(mode==="blocks"){const count=Math.max(1,Math.ceil(level*12)),bh=Math.max(4,(h-24)/12-3);for(let k=0;k<count;k++)ctx.fillRect(x,h-12-(k+1)*(bh+2),bw,bh)}
      else if(mode==="columns"){const peak=Math.max(bar,4);ctx.fillRect(x,h-peak,bw,peak);ctx.fillStyle="#d2f7ff";ctx.fillRect(x,h-peak-3,bw,3)}
      else ctx.fillRect(x,h-bar,bw,bar);
    }
  }
  function formatPomodoro(seconds){const value=Math.max(0,Math.ceil(seconds));return String(Math.floor(value/60)).padStart(2,"0")+":"+String(value%60).padStart(2,"0")}
  function drawPomodoro(ctx,w,h){const ratio=pomodoroRemaining/Math.max(1,Number($("#pomodoro-duration").value)||1500),cx=w/2,cy=h/2,r=Math.min(w,h)*.32;ctx.save();ctx.lineWidth=Math.max(7,w/110);ctx.strokeStyle="#1c3048";ctx.beginPath();ctx.arc(cx,cy,r,0,Math.PI*2);ctx.stroke();ctx.strokeStyle=pomodoroRunning?"#55d6ff":"#8a79e8";ctx.lineCap="round";ctx.beginPath();ctx.arc(cx,cy,r,-Math.PI/2,-Math.PI/2+Math.PI*2*Math.max(0,Math.min(1,ratio)));ctx.stroke();ctx.fillStyle="#eef6ff";ctx.textAlign="center";ctx.textBaseline="middle";ctx.font="600 "+Math.round(Math.min(w*.105,h*.42))+"px sans-serif";ctx.fillText(formatPomodoro(pomodoroRemaining),cx,cy);ctx.fillStyle="#8ba8c9";ctx.font="22px sans-serif";ctx.fillText(pomodoroRunning?"FOCUS IN PROGRESS":pomodoroRemaining===0?"SESSION COMPLETE":"POMODORO · READY",cx,cy+r*.48);ctx.restore()}
  function updatePomodoro(){const readout=$("#pomodoro-readout");if(readout)readout.textContent=formatPomodoro(pomodoroRemaining);const canvas=$("#visualizer-canvas");if(canvas&&$("#visualizer-style").value==="pomodoro")drawSpectrum([])}
  function stopPomodoro(){if(pomodoroTick){clearInterval(pomodoroTick);pomodoroTick=null}pomodoroRunning=false;$("#pomodoro-start").textContent="Start"}
  function startPomodoro(){if(pomodoroRemaining<=0)pomodoroRemaining=Number($("#pomodoro-duration").value)||1500;if(pomodoroTick)clearInterval(pomodoroTick);pomodoroRunning=true;$("#pomodoro-start").textContent="Pause";let last=Date.now();pomodoroTick=setInterval(()=>{if(!pomodoroRunning)return;const now=Date.now();pomodoroRemaining=Math.max(0,pomodoroRemaining-(now-last)/1000);last=now;updatePomodoro();if(pomodoroRemaining<=0){stopPomodoro();send({type:"media",action:"stop"});notify("Pomodoro complete — media playback stopped.");}},250);updatePomodoro()}
  $("#pomodoro-duration").addEventListener("change",()=>{stopPomodoro();pomodoroRemaining=Number($("#pomodoro-duration").value)||1500;updatePomodoro()});
  $("#pomodoro-start").addEventListener("click",()=>{if(pomodoroRunning){stopPomodoro();$("#pomodoro-start").textContent="Resume"}else startPomodoro()});
  $("#pomodoro-reset").addEventListener("click",()=>{stopPomodoro();pomodoroRemaining=Number($("#pomodoro-duration").value)||1500;$("#pomodoro-start").textContent="Start";updatePomodoro()});
  window.addEventListener("resize",()=>{resizeVisualizerCanvas();drawSpectrum(lastVisualizerValues||[])});
  let lastVisualizerValues=[];
  function visualizerFullscreen(on){const panel=$("#media-panel")||$(".media-panel");document.body.classList.toggle("visualizer-fullscreen",on);$("#visualizer-expand").setAttribute("aria-pressed",String(on));$("#visualizer-expand").textContent=on?"⤢ Exit full screen":"⛶ Full screen";if(on){panel?.requestFullscreen?.().catch(()=>{});resetIdle()}else if(document.fullscreenElement)document.exitFullscreen().catch(()=>{});}
  $("#visualizer-expand").addEventListener("click",()=>visualizerFullscreen(!document.body.classList.contains("visualizer-fullscreen")));
  document.addEventListener("fullscreenchange",()=>{if(!document.fullscreenElement){document.body.classList.remove("visualizer-fullscreen");$("#visualizer-expand").setAttribute("aria-pressed","false");$("#visualizer-expand").textContent="⛶ Full screen"}});
  function drawEqualizer(values){
    const canvas=$("#equalizer-canvas");if(!canvas)return;const ctx=canvas.getContext("2d"),w=canvas.width,h=canvas.height;ctx.clearRect(0,0,w,h);ctx.fillStyle="#07101e";ctx.fillRect(0,0,w,h);
    const labels=["32","64","125","250","500","1k","2k","4k","8k","16k"],gap=12,bw=(w-gap*11)/10;
    for(let i=0;i<10;i++){const start=Math.floor(i*32/10),end=Math.max(start+1,Math.floor((i+1)*32/10));const level=values.slice(start,end).reduce((a,v)=>a+(Number(v)||0),0)/(end-start);const x=gap+i*(bw+gap),segments=14,segGap=3,segH=(h-30-(segments-1)*segGap)/segments,on=Math.round(level*segments);
      for(let k=0;k<segments;k++){const y=h-22-(k+1)*segH-k*segGap;ctx.fillStyle=k<on?(k>11?"#ff6b78":k>8?"#ffc36b":"#4dd7a6"):"#17283b";ctx.fillRect(x,y,bw,segH)}
      ctx.fillStyle="#8da5c5";ctx.font="20px sans-serif";ctx.textAlign="center";ctx.fillText(labels[i],x+bw/2,h-5);
    }
  }
  function openSettings(){$("#settings-modal").classList.add("open")}
  $("#open-settings").addEventListener("click",openSettings);$("#settings-top").addEventListener("click",openSettings);$("#close-settings").addEventListener("click",()=>$("#settings-modal").classList.remove("open"));
  $("#settings-modal").addEventListener("click",e=>{if(e.target.id==="settings-modal")e.currentTarget.classList.remove("open")});
  $("#connect-button").addEventListener("click",connect);
  $("#remember-pin").addEventListener("change",()=>{if(!$("#remember-pin").checked){localStorage.removeItem("keypanel-remembered-pin");notify("Saved PIN removed from this browser.")}else notify("PIN will be remembered after the next connection attempt.")});
  function showView(view){
    if(!pages[view])return;
    activeView=view;clearTimeout(expandTimer);
    $$(".view").forEach(v=>v.classList.toggle("active",v.id==="view-"+view));
    $$("[data-view]").forEach(b=>b.classList.toggle("active",b.dataset.view===view));
    $("#page-name").textContent=pages[view][0];$("#page-title").textContent=pages[view][0];$("#page-subtitle").textContent=pages[view][1];
    if(view==="system")requestMonitor();
    if(view==="media")startMediaPolling();else {if(mediaPollTimer){clearInterval(mediaPollTimer);mediaPollTimer=null}if(visualizerPollTimer){clearInterval(visualizerPollTimer);visualizerPollTimer=null}}
  }
  let arrangeMode=false, arrangeSource=null, arrangePointer=null, arrangeTimer=null;
  const orderKey=el=>"keypanel-order:"+([...el.classList].find(c=>c==="macro-grid"||c==="numpad"||c==="player-controls"||c==="monitor-grid"||c==="browser-actions")||el.id||el.className||"surface");
  function restoreOrder(parent){const key=orderKey(parent),saved=readJSON(key,[]);if(!Array.isArray(saved)||!saved.length)return;const nodes=[...parent.children];const byId=new Map(nodes.map((node,i)=>[node.dataset.sortId||node.id||node.dataset.action+"-"+i,node]));saved.forEach(id=>{const node=byId.get(id);if(node)parent.append(node)})}
  function sortableId(node,index){return node.dataset.sortId||(node.id||node.dataset.action||node.dataset.key||node.dataset.media||node.textContent.trim().replace(/\\s+/g," ").slice(0,48))+"-"+index}
  function setArrangeMode(on){arrangeMode=on;document.body.classList.toggle("arrange-mode",on);const b=$("#arrange-global");if(b){b.classList.toggle("editing",on);b.setAttribute("aria-pressed",String(on));b.title=on?"Done arranging":"Arrange controls"};$(".macro-grid,.numpad,.player-controls,.monitor-grid,.browser-actions,.mouse-buttons,.mouse-page-controls,.volume-row").forEach(parent=>{[...parent.children].forEach((node,i)=>{node.dataset.sortId=sortableId(node,i);node.draggable=on;node.classList.toggle("arrange-item",on)});restoreOrder(parent)})}
  $("#arrange-global").addEventListener("click",()=>{setArrangeMode(!arrangeMode);notify(arrangeMode?"Control layout saved on this device.":"Drag controls to rearrange them. Tap Arrange again when finished.")});
  let arrangePress=null,arrangeMoved=false,arrangeLongTimer=null;
  document.addEventListener("pointerdown",e=>{if(!arrangeMode)return;const item=e.target.closest(".arrange-item");if(!item)return;arrangePress={item,x:e.clientX,y:e.clientY};arrangeMoved=false;arrangeLongTimer=setTimeout(()=>{if(!arrangePress)return;arrangeSource=item;item.classList.add("arrange-grabbed");navigator.vibrate?.(18)},360)});
  document.addEventListener("pointermove",e=>{if(!arrangePress||!arrangeSource)return;if(Math.hypot(e.clientX-arrangePress.x,e.clientY-arrangePress.y)<5)return;arrangeMoved=true;const target=document.elementFromPoint(e.clientX,e.clientY)?.closest(".arrange-item");if(!target||target===arrangeSource||target.parentElement!==arrangeSource.parentElement)return;const rect=target.getBoundingClientRect();target.parentElement.insertBefore(arrangeSource,e.clientY<rect.top+rect.height/2?target:target.nextSibling)});
  function finishArrangePointer(){if(arrangeLongTimer)clearTimeout(arrangeLongTimer);if(arrangeSource){const parent=arrangeSource.parentElement;localStorage.setItem(orderKey(parent),JSON.stringify([...parent.children].map((n,i)=>sortableId(n,i))));arrangeSource.classList.remove("arrange-grabbed");arrangeSource=null}arrangePress=null;arrangeMoved=false}
  document.addEventListener("pointerup",finishArrangePointer);document.addEventListener("pointercancel",finishArrangePointer);
  document.addEventListener("click",e=>{if(arrangeMode&&e.target.closest(".arrange-item")){e.preventDefault();e.stopImmediatePropagation()}},true);
  document.addEventListener("dragstart",e=>{if(!arrangeMode)return;const item=e.target.closest(".arrange-item");if(!item)return;arrangeSource=item;e.dataTransfer.effectAllowed="move";e.dataTransfer.setData("text/plain",item.dataset.sortId)});
  document.addEventListener("dragover",e=>{if(arrangeMode&&e.target.closest(".arrange-item"))e.preventDefault()});
  document.addEventListener("drop",e=>{if(!arrangeMode||!arrangeSource)return;const target=e.target.closest(".arrange-item"),parent=target?.parentElement;if(!target||!parent||parent!==arrangeSource.parentElement)return;e.preventDefault();const r=target.getBoundingClientRect();parent.insertBefore(arrangeSource,e.clientY<r.top+r.height/2?target:target.nextSibling);localStorage.setItem(orderKey(parent),JSON.stringify([...parent.children].map((n,i)=>sortableId(n,i))));arrangeSource=null});
  document.addEventListener("dragend",()=>{arrangeSource=null});
  $("[data-view]").forEach(button=>button.addEventListener("click",e=>{e.preventDefault();showView(button.dataset.view)}));
  $$("[data-browser-hotkey]").forEach(b=>b.addEventListener("click",()=>{send({type:"hotkey",combo:b.dataset.browserHotkey});logCommand("Browser shortcut: "+b.textContent.trim())}));
  $$("[data-go]").forEach(b=>b.addEventListener("click",()=>showView(b.dataset.go)));
  $("#edit-toggle").addEventListener("click",()=>{editMode=!editMode;$("#edit-toggle").classList.toggle("editing",editMode);$("#edit-toggle").querySelector("span").textContent=editMode?"Done editing":"Edit deck";renderMacros();notify(editMode?"Tap a tile to edit; use the arrows to arrange tiles.":"Deck layout saved.")});
  $("#profile-select").value=profiles[activeProfile]?activeProfile:"Default";if(!profiles[activeProfile])activeProfile="Default";$("#profile-select").onchange=e=>{const selected=e.target.value;if(!Array.isArray(profiles[selected]))return;activeProfile=selected;macros=profiles[selected].map(m=>({...m}));editMode=false;$("#edit-toggle").classList.remove("editing");$("#edit-toggle").querySelector("span").textContent="Edit deck";persistMacros();renderMacros();logCommand("Loaded "+activeProfile+" profile");notify(activeProfile+" profile loaded.")};
  $("#add-macro").addEventListener("click",()=>openMacro());$("#macro-close").addEventListener("click",()=>$("#macro-modal").classList.remove("open"));$("#macro-save").addEventListener("click",()=>{const label=$("#macro-label").value.trim(),type=$("#macro-type").value,command=$("#macro-command").value.trim();if(!label){notify("Enter a label.");return}const m={label,icon:$("#macro-icon").value||"⚡",color:$("#macro-color").value,size:$("#macro-size").value||"normal",sub:command,action:type==="media"?"media":type==="app"?"app.launch":type==="lock"?"pc.lock":type==="explorer"?"pc.explorer":type==="taskManager"?"pc.taskManager":"hotkey",command};if(type==="media")m.media=command;if(type==="app")m.app=command;const list=macroTarget==="deck"?macros:(surfaceMacros[macroTarget]||(surfaceMacros[macroTarget]=[]));if(editIndex<0)list.push(m);else list[editIndex]=m;if(macroTarget==="deck"){persistMacros();renderMacros()}else{persistSurfaceMacros();renderSurfaceMacros(macroTarget)}$("#macro-modal").classList.remove("open");logCommand("Saved macro: "+label)});$("#macro-delete").addEventListener("click",()=>{if(editIndex>=0){const list=macroTarget==="deck"?macros:(surfaceMacros[macroTarget]||[]);list.splice(editIndex,1);if(macroTarget==="deck"){persistMacros();renderMacros()}else{persistSurfaceMacros();renderSurfaceMacros(macroTarget)}$("#macro-modal").classList.remove("open");logCommand("Deleted macro")}});$("#add-numpad-macro").addEventListener("click",()=>openMacro(-1,"numpad"));$("#add-mouse-macro").addEventListener("click",()=>openMacro(-1,"mouse"));$("#mouse-macros-edit").addEventListener("click",()=>{mouseMacrosEditMode=!mouseMacrosEditMode;const b=$("#mouse-macros-edit");b.setAttribute("aria-pressed",String(mouseMacrosEditMode));b.textContent=mouseMacrosEditMode?"✓ Done arranging":"✣ Arrange / Edit";renderSurfaceMacros("mouse");notify(mouseMacrosEditMode?"Tap a mouse macro to edit it, or drag/use arrows to rearrange.":"Mousepad macro layout saved.")});renderMacros();renderSurfaceMacros("numpad");renderSurfaceMacros("mouse");applyAllGridLayouts();$("#deck-grid-layout").addEventListener("change",e=>saveGridLayout("deck",e.target.value));$("#apps-grid-layout").addEventListener("change",e=>saveGridLayout("apps",e.target.value));window.addEventListener("resize",()=>{applyAllGridLayouts()},{passive:true});window.addEventListener("orientationchange",()=>setTimeout(applyAllGridLayouts,80),{passive:true});if("ResizeObserver" in window){const gridObserver=new ResizeObserver(()=>applyAllGridLayouts());gridObserver.observe($("#macro-grid"));gridObserver.observe($("#apps-grid"));}
  let dragged=null;
  $("#macro-grid").addEventListener("dragstart",e=>{if(!editMode)return;dragged=e.target.closest(".macro-card");if(dragged)e.dataTransfer.effectAllowed="move"});
  $("#macro-grid").addEventListener("dragover",e=>{if(editMode)e.preventDefault()});
  $("#macro-grid").addEventListener("drop",e=>{if(!editMode||!dragged)return;e.preventDefault();const target=e.target.closest(".macro-card");if(target&&target!==dragged){const cards=$$(".macro-card"),a=cards.indexOf(dragged),b=cards.indexOf(target);if(a<b)target.after(dragged);else target.before(dragged);saveOrder()}dragged=null});
  function saveOrder(){localStorage.setItem("keypanel-web-order",JSON.stringify($$(".macro-card").map(c=>c.outerHTML)))}
  // Restore a saved tile order by matching the stable action/app/media attributes.
  try{const order=JSON.parse(localStorage.getItem("keypanel-web-order")||"null");if(order){const keys=order.map(html=>{const t=document.createElement("div");t.innerHTML=html;const c=t.firstElementChild;return c&&[c.dataset.action,c.dataset.app,c.dataset.media].join("|")});keys.forEach(k=>{const card=$$(".macro-card").find(c=>[c.dataset.action,c.dataset.app,c.dataset.media].join("|")===k);if(card)$("#macro-grid").append(card)})}}catch{}
  // Macro cards are rendered with their own action handlers by renderMacros().
  $$("[data-media]").forEach(b=>b.addEventListener("click",()=>send({type:"media",action:b.dataset.media})));
  $$("[data-key]").forEach(b=>b.addEventListener("click",()=>send({type:"key.tap",key:b.dataset.key})));
  $$("[data-click]").forEach(b=>b.addEventListener("click",()=>send({type:"mouse.click",button:b.dataset.click})));
  $$("[data-scroll]").forEach(b=>b.addEventListener("click",()=>send({type:"mouse.scroll",delta:Number(b.dataset.scroll)})));
  const pad=$("#trackpad");
  const speedControl=$("#mouse-sensitivity");
  let mouseSensitivity=Number(localStorage.getItem("keypanel-mouse-sensitivity")||"3.5");
  if(speedControl){speedControl.value=String(mouseSensitivity);speedControl.addEventListener("change",()=>{mouseSensitivity=Number(speedControl.value)||3.5;localStorage.setItem("keypanel-mouse-sensitivity",String(mouseSensitivity))})}
  let pendingMouseX=0,pendingMouseY=0,mouseFlushQueued=false,fractionalMouseX=0,fractionalMouseY=0;
  let lastMouseDiagnostic=0;
  function flushMouseMove(force=false){
    mouseFlushQueued=false;
    if(!pendingMouseX&&!pendingMouseY)return;
    // Keep the outbound queue short: a large backlog makes the cursor appear to pause,
    // then catch up after the user's finger has already moved on.
    if(!force&&socket&&socket.readyState===WebSocket.OPEN&&socket.bufferedAmount>8192){mouseFlushQueued=true;requestAnimationFrame(flushMouseMove);return}
    const dx=pendingMouseX,dy=pendingMouseY;pendingMouseX=0;pendingMouseY=0;
    const diagnostic=Date.now()-lastMouseDiagnostic>=1000;
    if(diagnostic)lastMouseDiagnostic=Date.now();
    send({type:"mouse.move",dx,dy,diagnostic});
  }
  function queueMouseMove(dx,dy){pendingMouseX+=dx;pendingMouseY+=dy;if(!mouseFlushQueued){mouseFlushQueued=true;requestAnimationFrame(flushMouseMove)}}
  function clearTrackpad(){lastPointer=null;pointerStart=null;pendingMouseX=0;pendingMouseY=0;mouseFlushQueued=false;fractionalMouseX=0;fractionalMouseY=0}
  pad.addEventListener("contextmenu",e=>e.preventDefault());
  const activeTouches=new Map();let longPressTimer=null,longPressFired=false,pinchStartDistance=0,pinchLastDistance=0,pinchZoomRemainder=0;
  const touchDistance=()=>{const pts=[...activeTouches.values()];return pts.length>=2?Math.hypot(pts[0].x-pts[1].x,pts[0].y-pts[1].y):0};
  function sendZoomWheel(direction){send({type:"mouse.scroll",delta:direction*120,control:true})}
  function finishLongPress(){if(longPressTimer){clearTimeout(longPressTimer);longPressTimer=null}}
  pad.addEventListener("pointerdown",e=>{
    if(e.pointerType==="mouse"&&e.button!==0)return;e.preventDefault();activeTouches.set(e.pointerId,{x:e.clientX,y:e.clientY});
    if(activeTouches.size===1){pointerStart={x:e.clientX,y:e.clientY};lastPointer={x:e.clientX,y:e.clientY};pointerMoved=false;longPressFired=false;fractionalMouseX=0;fractionalMouseY=0;finishLongPress();longPressTimer=setTimeout(()=>{if(activeTouches.size===1&&!pointerMoved){longPressFired=true;send({type:"mouse.click",button:"right"});pad.classList.add("right-clicked")}},520)}
    else if(activeTouches.size===2){finishLongPress();lastPointer=null;pinchStartDistance=touchDistance();pinchLastDistance=pinchStartDistance}
    try{pad.setPointerCapture(e.pointerId)}catch{}
  });
  pad.addEventListener("pointermove",e=>{
    if(!activeTouches.has(e.pointerId))return;e.preventDefault();activeTouches.set(e.pointerId,{x:e.clientX,y:e.clientY});
    if(activeTouches.size>=2){const distance=touchDistance();if(pinchLastDistance>0){pinchZoomRemainder+=distance-pinchLastDistance;while(Math.abs(pinchZoomRemainder)>=12){const dir=pinchZoomRemainder>0?1:-1;sendZoomWheel(dir);pinchZoomRemainder-=dir*12}}pinchLastDistance=distance;return}
    if(!lastPointer||!pointerStart)return;
    const samples=typeof e.getCoalescedEvents==="function"?e.getCoalescedEvents():[e];
    for(const sample of (samples.length?samples:[e])){const rawX=sample.clientX-lastPointer.x,rawY=sample.clientY-lastPointer.y;if(Math.hypot(sample.clientX-pointerStart.x,sample.clientY-pointerStart.y)>7){pointerMoved=true;finishLongPress()}lastPointer={x:sample.clientX,y:sample.clientY};if(rawX||rawY){const gain=mouseSensitivity*(1+Math.min(1.5,Math.hypot(rawX,rawY)/18)*0.35);const totalX=fractionalMouseX+rawX*gain,totalY=fractionalMouseY+rawY*gain;const dx=Math.trunc(totalX),dy=Math.trunc(totalY);fractionalMouseX=totalX-dx;fractionalMouseY=totalY-dy;if(dx||dy)queueMouseMove(dx,dy)}}
  });
  function endTouch(e){finishLongPress();activeTouches.delete(e.pointerId);pad.classList.remove("right-clicked");if(activeTouches.size===0){if(pointerStart&&!pointerMoved&&!longPressFired)send({type:"mouse.click",button:"left"});if(pendingMouseX||pendingMouseY)flushMouseMove(true);clearTrackpad();pinchStartDistance=pinchLastDistance=pinchZoomRemainder=0}else if(activeTouches.size===1){const remaining=[...activeTouches.values()][0];lastPointer={...remaining};pointerStart={...remaining};pointerMoved=true}}
  pad.addEventListener("pointerup",endTouch);pad.addEventListener("pointercancel",endTouch);pad.addEventListener("lostpointercapture",endTouch);

  const wheel=$("#scroll-wheel");
  // Windows expects wheel deltas in WHEEL_DELTA (120) units. Accumulate
  // high-resolution touchpad and drag input so sub-120 deltas still scroll.
  let scrollRemainder=0;
  const scrollBy=delta=>{
    scrollRemainder+=Math.max(-600,Math.min(600,Number(delta)||0));
    const amount=Math.trunc(scrollRemainder/120)*120;
    if(!amount)return false;
    scrollRemainder-=amount;
    return send({type:"mouse.scroll",delta:Math.max(-600,Math.min(600,amount))});
  };
  wheel.addEventListener("wheel",e=>{e.preventDefault();const scale=e.deltaMode===1?40:e.deltaMode===2?window.innerHeight:1;scrollBy(e.deltaY*scale)}, {passive:false});
  let wheelY=null;
  wheel.addEventListener("pointerdown",e=>{wheelY=e.clientY;wheel.setPointerCapture(e.pointerId)});
  wheel.addEventListener("pointermove",e=>{if(wheelY===null)return;const dy=e.clientY-wheelY;wheelY=e.clientY;if(Math.abs(dy)>1)scrollBy(dy*4)});
  ["pointerup","pointercancel","lostpointercapture"].forEach(ev=>wheel.addEventListener(ev,()=>wheelY=null));
  pad.addEventListener("wheel",e=>{e.preventDefault();scrollBy(e.deltaY)}, {passive:false});
  $("#refresh-monitor").addEventListener("click",requestMonitor);
  $("#standby-now").addEventListener("click",()=>{const mode=$("#standby-mode").value;$("#settings-modal").classList.remove("open");showStandby(true,mode)});
  function updateStandby(){const now=new Date();$("#standby-clock").textContent=now.toLocaleTimeString([],{hour:"2-digit",minute:"2-digit"});$("#standby-date").textContent=now.toLocaleDateString(undefined,{weekday:"long",month:"long",day:"numeric"});$("#standby-system").textContent=paired?$("#mini-host").textContent+" · CPU "+$("#mini-cpu").textContent+" · RAM "+$("#mini-ram").textContent:"KEYPANEL · READY"}
  function applyStandbyFit(){const fit=$("#standby-fit").value||"contain";$("#standby-image").style.objectFit=fit;$("#standby-video").style.objectFit=fit;return fit}
  function showStandby(force=false,modeOverride=null){
    if(mediaIsPlaying&&!force){resetIdle();return}
    const e=$("#standby-screen"),mode=modeOverride||localStorage.getItem("keypanel-standby-mode")||"clock",image=$("#standby-image"),video=$("#standby-video");
    e.className="standby-screen show mode-"+mode;applyStandbyFit();
    image.style.display=mode==="media"&&image.getAttribute("src")?"block":"none";
    video.style.display=mode==="media"&&video.getAttribute("src")?"block":"none";
    updateStandby();
    if(mode==="media"&&video.getAttribute("src"))video.play().catch(()=>{});else video.pause();
    // The fixed overlay already fills the viewport. Automatic timers cannot request browser fullscreen.
  }
  function wakeStandby(){$("#standby-screen").classList.remove("show");$("#standby-video").pause();resetIdle()}
  function resetIdle(){clearTimeout(idleTimer);const seconds=Number($("#standby-delay").value||30);if(seconds)idleTimer=setTimeout(showStandby,seconds*1000)}
  $("#standby-mode").value=localStorage.getItem("keypanel-standby-mode")||"clock";$("#standby-fit").value=localStorage.getItem("keypanel-standby-fit")||"contain";applyStandbyFit();
  $("#standby-delay").addEventListener("change",resetIdle);$("#standby-mode").addEventListener("change",updateStandbyStudioPreview);$("#standby-fit").addEventListener("change",applyStandbyFit);
  $("#standby-apply").addEventListener("click",()=>{const mode=$("#standby-mode").value,fit=applyStandbyFit();localStorage.setItem("keypanel-standby-mode",mode);localStorage.setItem("keypanel-standby-fit",fit);resetIdle();updateStandbyStudioPreview();if($("#standby-screen").classList.contains("show"))showStandby();notify("Standby settings applied.")});
  function updateStandbyStudioPreview(){const preview=$("#standby-studio-preview");if(!preview)return;const now=new Date();preview.dataset.mode=$("#standby-mode").value;preview.querySelector("strong").textContent=now.toLocaleTimeString([],{hour:"2-digit",minute:"2-digit"});preview.querySelector("span:last-child").textContent=now.toLocaleDateString(undefined,{weekday:"long",day:"2-digit",month:"long"}).toUpperCase()}
  ["pointerdown","keydown","touchstart"].forEach(ev=>document.addEventListener(ev,()=>{$("#standby-screen").classList.contains("show")?wakeStandby():resetIdle()},{passive:true}));resetIdle();setInterval(()=>{if($("#standby-screen").classList.contains("show"))updateStandby()},1000);
  function setMaximized(active){
    document.body.classList.toggle("maximized",active);
    $("#maximize-toggle").textContent=active?"⤢":"⛶";
    $("#maximize-toggle").setAttribute("aria-label",active?"Restore normal workspace":"Maximize phone workspace");
    $("#maximize-toggle").setAttribute("aria-pressed",String(active));
  }
  async function toggleWorkspace(active){
    // CSS maximization is the reliable fallback; browser fullscreen is an enhancement.
    setMaximized(active);
    if(active&&document.documentElement.requestFullscreen&&!document.fullscreenElement){try{await document.documentElement.requestFullscreen()}catch{ /* Keep CSS maximized when browser fullscreen is denied. */ }}
    else if(!active&&document.fullscreenElement===document.documentElement){try{await document.exitFullscreen()}catch{}}
  }
  $("#maximize-toggle").addEventListener("click",()=>toggleWorkspace(!document.body.classList.contains("maximized")));
  document.addEventListener("fullscreenchange",()=>{resizeVisualizerCanvas();drawSpectrum(lastVisualizerValues||[]);if(!document.fullscreenElement&&document.body.classList.contains("maximized"))setMaximized(false)});
  $("#apps-edit").addEventListener("click",()=>{appsEditMode=!appsEditMode;$("#apps-edit").textContent=appsEditMode?"✓ Done arranging":"✣ Arrange / Edit";renderApps(currentApps)});
  $("#app-edit-save").addEventListener("click",()=>{const id=$("#app-edit-modal").dataset.appId;appEdits[id]={name:$("#app-edit-name").value.trim(),icon:$("#app-edit-icon").value.trim()||"▣"};localStorage.setItem("keypanel-app-edits",JSON.stringify(appEdits));$("#app-edit-modal").classList.remove("open");renderApps(currentApps)});
  $("#app-edit-close").addEventListener("click",()=>$("#app-edit-modal").classList.remove("open"));
  document.addEventListener("keydown",e=>{if(e.altKey&&e.key>="1"&&e.key<="7"){e.preventDefault();showView(["deck","media","apps","numpad","mouse","system"][Number(e.key)-1])}else if(!e.ctrlKey&&!e.altKey&&!e.metaKey&&e.key>="1"&&e.key<="9"&&!["INPUT","SELECT","TEXTAREA"].includes(document.activeElement.tagName)){const m=macros[Number(e.key)-1];if(m){e.preventDefault();runMacro(m)}}else if(e.key==="Escape"){wakeStandby();$("#macro-modal").classList.remove("open");}});
  $("#refresh-apps").addEventListener("click",requestApps);
  $("#apps-search").addEventListener("input",()=>renderApps(currentApps));
  $("#app-profile-select").addEventListener("change",e=>{activeAppProfile=e.target.value;localStorage.setItem("keypanel-active-app-profile",activeAppProfile);renderApps(currentApps)});
  $("#app-profile-create").addEventListener("click",openAppProfileEditor);
  $("#app-profile-close").addEventListener("click",()=>$("#app-profile-modal").classList.remove("open"));
  $("#app-profile-save").addEventListener("click",saveAppProfile);
  $("#app-profile-delete").addEventListener("click",()=>{if(activeAppProfile==="All apps")return;delete appProfiles[activeAppProfile];localStorage.setItem("keypanel-app-profiles",JSON.stringify(appProfiles));activeAppProfile="All apps";refreshAppProfileSelect();$("#app-profile-modal").classList.remove("open");renderApps(currentApps);notify("Custom app profile deleted.")});
  refreshAppProfileSelect();
  setConnected(false);
  if(connectionConfig){$("#modal-note").textContent="Restoring saved PC connection…";setTimeout(()=>openSocket(true),250)}
  // Chrome's own menu controls installation; KeyPanel does not add a second install button.
  // Only the HTTPS-hosted web app registers a PWA worker. The Windows Companion and
  // Android WebView keep their own asset/version lifecycle and must not be intercepted.
  const pwaHost=(location.protocol==="https:" || location.hostname==="localhost" || location.hostname==="127.0.0.1") && !packagedAndroid;
  if("serviceWorker" in navigator){
    if(pwaHost)navigator.serviceWorker.register("./sw.js",{scope:"./"}).catch(()=>{});
    else navigator.serviceWorker.getRegistrations().then(registrations=>registrations.forEach(registration=>registration.unregister())).catch(()=>{});
  }
  if("caches" in window && !pwaHost)caches.keys().then(keys=>Promise.all(keys.filter(key=>key.startsWith("keypanel-web-")).map(key=>caches.delete(key)))).catch(()=>{});
  setInterval(()=>{if(paired)requestMonitor()},5000);
})();