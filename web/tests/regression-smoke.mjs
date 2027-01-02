import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";

const root = process.cwd();
const read = (p) => fs.readFileSync(path.join(root, p), "utf8");
const html = read("web/index.html");
const js = read("web/app.js");
const cs = read("windows/KeyPanel.Companion/Program.cs");
const css = read("web/styles.css");
const sw = read("web/sw.js");
const manifest = JSON.parse(read("web/manifest.webmanifest"));

assert.doesNotThrow(() => new Function(js), "Web App JavaScript must parse");

const ids = [...html.matchAll(/\bid="([^"]+)"/g)].map((m) => m[1]);
const idSet = new Set(ids);
assert.equal(ids.length, idSet.size, "HTML IDs must be unique");
const refs = [...js.matchAll(/\$\(["']#([A-Za-z0-9_-]+)["']\)/g)].map((m) => m[1]);
const missing = [...new Set(refs.filter((id) => !idSet.has(id)))];
assert.deepEqual(missing, [], "Every literal JS #id selector must exist in index.html");

const keyNames = [...new Set([...html.matchAll(/data-key="([^"]+)"/g)].map((m) => m[1]))];
const keyMethod = cs.match(/public static bool Key\(string key\)[\s\S]*?\n    }\n    public static bool Hotkey/)?.[0];
assert.ok(keyMethod, "Windows Native.Key handler must exist");
for (const key of keyNames) {
  assert.ok(keyMethod.includes('"' + key.toUpperCase() + '"'), "Missing Windows key mapping: " + key);
}
for (const command of ["key.tap", "mouse.move", "mouse.click", "mouse.scroll"]) {
  assert.ok(js.includes('type:"' + command + '"'), "Web App must send " + command);
  assert.ok(cs.includes('type == "' + command + '"'), "Windows Companion must handle " + command);
}
for (const api of ["SendInput", "GetCursorPos", "SetCursorPos"]) {
  assert.ok(cs.includes(api), "Windows native input API missing: " + api);
}
assert.ok(cs.includes("if (!Native.Move("), "Mouse movement failures must be reported");
assert.ok(cs.includes("private static bool StartReceiver()"), "Receiver startup must report failure");
assert.ok(cs.includes("private static bool StartWebAppServer()"), "Web App startup must report failure");
assert.ok(js.includes('$("#dashboard-connection").textContent="Paired · Live telemetry (PIN-authenticated WS)"'), "Connection status must describe the actual non-TLS transport");

assert.ok(js.includes('else if(msg.type==="ok"||msg.type==="error")handleCommandReply(msg)'), "Web App must process Companion command replies");
assert.ok(js.includes("const pendingCommands=new Map()"), "Phone Web App must track pending command acknowledgements");
assert.ok(js.includes('data.type==="mouse.move"&&data.diagnostic===true'), "Mouse motion diagnostics must be throttled");
assert.ok(js.includes("No Windows acknowledgement for"), "Missing Companion replies must be visible on the phone");
assert.ok(cs.includes('requestId = root.TryGetProperty("requestId"'), "Companion must read command correlation IDs");
assert.ok(cs.includes('new { type = "ok", requestId }'), "Companion must echo command acknowledgements");
assert.ok(cs.includes("await session.TryPauseAsync()") && cs.includes("await session.TryPlayAsync()"), "Media Center must call explicit play and pause session controls");
assert.ok(cs.includes("KeyEvent((ushort)vk, false, true) && KeyEvent((ushort)vk, true, true)"), "Windows multimedia key fallback must use extended-key flags");


assert.ok(cs.includes("Companion Windows session "), "Input failures must report the Windows session");
assert.ok(js.includes('const WEB_BUILD_ID = "2027.01.02-pomodoro-visualizer-1"'), "Web App must identify its deployed build");
assert.ok(js.includes('$$("[data-browser-hotkey]").forEach'), "Browser hotkey initialization must use the all-matches selector");
assert.ok(!/(?<!\$)\$\("\[data-browser-hotkey\]"\)\.forEach/.test(js), "Single-element querySelector must not be used as an array forEach");
assert.ok(js.includes('"Web App "+WEB_BUILD_ID+" ↔ Companion "+msg.buildId'), "Phone must display the active Web App and Companion build pair");

assert.ok(cs.includes('buildId = "2027.01.02-pomodoro-visualizer-1"'), "Companion must identify its deployed build");
assert.ok(cs.includes('new { type = "ok", requestId, message = "Launching app" }'), "App launch acknowledgement must be correlated");


assert.ok(js.includes("let scrollRemainder=0"), "High-resolution scroll input must be accumulated");
assert.ok(js.includes("Math.trunc(scrollRemainder/120)*120"), "Windows wheel messages must use 120-unit increments");

assert.ok(!js.includes("Securely paired"), "Plain ws:// must not be labelled secure");
assert.ok(!js.includes('logCommand("Triggered "+m.label)'), "Macros must not claim success on send attempt");
console.log("KeyPanel regression smoke checks passed.");
console.log("Checked " + idSet.size + " HTML IDs, " + keyNames.length + " keypad keys, and keyboard/mouse protocol handlers.");

assert.ok(html.includes('data-key="CLEAR"'), "Numpad Clear control must remain available");
assert.ok(cs.includes('"CLEAR" => 0x2E'), "Numpad Clear must map to the Windows Delete key for reliable field clearing");
assert.ok((html.match(/class="browser-controls"/g)||[]).length >= 2, "Browser tab controls must be available on both Deck and Mouse views");
assert.ok(!html.includes('id="restore-workspace"'), "Duplicate restore button must be removed");
assert.ok(!js.includes('$("#restore-workspace")'), "Maximize restore must use the single topbar toggle");

const mouseView = html.match(/<section class="view" id="view-mouse">([\s\S]*?)<\/section>/)?.[1] || "";
assert.ok(mouseView.includes('class="browser-controls"'), "Mouse view must contain browser tab controls");
assert.equal((html.match(/id="maximize-toggle"/g)||[]).length, 1, "Only one maximize/restore toggle may be present");

assert.ok(html.includes('id="remember-pin"'), "Pairing PIN can be remembered with explicit opt-in");
assert.ok(js.includes('keypanel-remembered-pin'), "Remembered PIN must be stored separately and only by opt-in");
assert.ok(css.includes(".settings-modal{max-height:calc(100dvh - 36px);overflow-y:auto"), "Settings dialog must scroll within the viewport");
assert.ok(html.includes('id="standby-studio-preview"'), "Settings must include a standby screen studio preview");
assert.ok(js.includes("video/mp4"), "Web App must accept MP4 standby videos");
assert.ok(js.includes('item.type==="video/mp4"'), "MP4 library items must play as fullscreen standby video");
assert.ok(html.includes('<option value="media">Image / animation only · no details</option>'), "Standby must offer media-only mode without on-screen details");
assert.ok(html.includes('id="standby-video"'), "Standby overlay must include a dedicated video surface");
assert.ok(js.includes('function showStandby(force=false,modeOverride=null)') && js.includes('showStandby(true,mode)'), "Standby preview must use the selected scene and work during media playback");
assert.ok(!js.includes('if(document.documentElement.requestFullscreen&&!document.fullscreenElement)document.documentElement.requestFullscreen().catch(()=>{})'), "Standby must not rely on timer-triggered browser fullscreen");
assert.ok(js.includes('Keep CSS maximized when browser fullscreen is denied.') && js.includes('aria-pressed",String(active)'), "Workspace maximize must work even when browser fullscreen is denied");
assert.ok(!html.includes('id="standby-exit"'), "Standby overlay must not show a close button");
assert.ok(!js.includes('$("#standby-exit")'), "Standby must not bind a close button");
assert.ok(js.includes("Standby media uploaded and selected in the shared KeyPanel library."), "Uploaded standby media must be saved to the shared library");
assert.ok(css.includes(".standby-screen.mode-samurai{background:radial-gradient"), "Samurai standby must use the redesigned cinematic treatment");

assert.ok(cs.includes("private static async Task HandleStandbyApi"), "Windows Companion must provide the shared standby library API");
assert.ok(cs.includes('request.Url?.AbsolutePath.StartsWith("/api/standby"'), "Companion must route shared standby API requests");
assert.ok(cs.includes('Access-Control-Allow-Headers'), "Shared library must support cross-origin phone WebView requests");
assert.ok(cs.includes('JsonSerializerDefaults.Web'), "Shared library API must return camel-case JSON for the Web App");
assert.ok(cs.includes("X-KeyPanel-PIN"), "Shared standby API must require the pairing PIN");
assert.ok(cs.includes("12L * 1024 * 1024"), "Shared standby uploads must enforce the 12 MB limit");
assert.ok(cs.includes('"video/mp4"'), "Companion API must accept MP4 standby uploads");
assert.ok(js.includes("async function syncStandbyLibrary()"), "Web App must synchronize the shared standby library");
assert.ok(js.includes("keypanel-standby-selected-id"), "Selected standby artwork must be cached for offline restoration");
assert.ok(js.includes("Standby media uploaded and selected in the shared KeyPanel library."), "Uploads must target the shared Companion library");

assert.ok(js.includes("socket.bufferedAmount>8192"), "Mouse movement must avoid large stale WebSocket backlogs");
assert.ok(js.includes("flushMouseMove(true)"), "Mouse pointer release must flush the final movement batch");
assert.ok(cs.includes("return SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 1;"), "Companion mouse movement must use one relative SendInput call");


assert.ok(css.includes(".sidebar{display:none!important}"), "Landscape touch devices must not waste screen width on the desktop sidebar");
assert.ok(css.includes("grid-template-columns:repeat(6,minmax(0,1fr))!important"), "Landscape phone navigation must expose all six sections");
assert.ok(css.includes("#view-media>.section-heading{margin-bottom:7px}"), "Landscape Media Center must use the compact player layout");
assert.ok(css.includes("#view-numpad.active{display:flex;flex-direction:column;align-items:center}"), "Numpad must be centered and scaled for landscape phones");
assert.ok(css.includes("#view-mouse.active{display:flex;flex-direction:column;align-items:center}"), "Mousepad must be centered when opened");
assert.ok(css.includes("#view-system{padding-bottom:10px}"), "System Monitor must retain scrollable space above the phone navigation");
assert.ok(css.includes("grid-template-columns:repeat(4,minmax(0,1fr))"), "Landscape System Monitor summary must compact into four columns");

assert.ok(html.includes('id="standby-image"'), "Standby must have a dedicated still-image/GIF layer");
assert.ok(css.includes(".standby-screen.mode-media .standby-image{display:block}"), "Media-only standby must show still images and GIFs above its black base");
assert.ok(js.includes('image.src=activeStandbyObjectUrl;image.style.display="block"'), "Selecting a still image or GIF must bind it to the visible standby image layer");
assert.ok(js.includes("if(rememberedPin&&settings.host){connectionConfig="), "A remembered phone pairing must reconnect automatically when the Companion is available");
assert.ok(cs.includes("LoadOrCreatePairingPin") && cs.includes("pairing.pin"), "Windows Companion must persist its pairing PIN across restarts");
assert.ok(js.includes('const WEB_BUILD_ID = "2027.01.02-pomodoro-visualizer-1"'), "Web App build identifier must match the auto-pair update");
assert.ok(cs.includes('buildId = "2027.01.02-pomodoro-visualizer-1"'), "Companion build identifier must match the auto-pair update");

assert.ok(js.includes('$("#standby-image").removeAttribute("src");$("#standby-image").style.display="none"'), "Removing the selected standby item must clear its image layer");
assert.ok(js.includes('$("#standby-video").pause();$("#standby-video").removeAttribute("src")'), "Removing the selected standby item must stop and clear video playback");

assert.ok(cs.includes("CreateKeyPanelTrayIcon()"), "Companion must use its custom KeyPanel tray icon");
assert.ok(cs.includes("_tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowDashboard(); }"), "A left click on the tray icon must open the dashboard");
assert.ok(!cs.includes("_tray.DoubleClick += (_, _) => ShowPin();"), "The old double-click PIN action must not override the left-click dashboard action");

assert.ok(html.includes('id="deck-grid-layout"') && html.includes('id="apps-grid-layout"'), "Deck and Apps must have independent grid controls");
assert.ok(html.includes('<option value="auto">Auto</option>') && html.includes('<option value="3x5">3 × 5</option>'), "Grid controls must include Auto and manual grid presets");
assert.ok(js.includes('keypanel-grid-layouts'), "Grid choices must persist locally per section and orientation");
assert.ok(js.includes('function autoGridLayout(kind,element)'), "Auto layout must calculate a responsive grid from available viewport space");
assert.ok(js.includes('window.addEventListener("orientationchange"'), "Grid must recalculate when phone orientation changes");
assert.ok(js.includes('new ResizeObserver'), "Grid must recalculate when the available container width changes");
assert.ok(css.includes('repeat(var(--keypanel-grid-columns,3),minmax(0,1fr))'), "Grid columns must be controlled by the selected layout");
assert.ok(css.includes('calc((100dvh - 120px) / max(1, var(--keypanel-grid-rows, 3)))'), "Icon card sizing must adapt to the available landscape height");
console.log("Responsive grid layout checks passed.");


assert.ok(html.includes('rel="manifest"') && !html.includes('id="install-app"'), "Keep manifest for Chrome menu installation without a custom header install button");
assert.ok(manifest.icons.some(icon=>icon.sizes==="192x192") && manifest.icons.some(icon=>icon.sizes==="512x512"), "PWA manifest must include 192px and 512px app icons");
assert.ok(manifest.display==="standalone" && manifest.start_url, "PWA manifest must launch in standalone app mode");
assert.ok(!js.includes("beforeinstallprompt") && !js.includes("promptEvent.prompt()"), "Remove the custom Chrome install prompt function");
assert.ok(js.includes('navigator.serviceWorker.register("./sw.js"') && js.includes('const pwaHost=(location.protocol==="https:" || location.hostname==="localhost" || location.hostname==="127.0.0.1")'), "PWA service worker must register only on HTTPS or localhost, and not in packaged Android");
assert.ok(sw.includes("keypanel-web-v10") && sw.includes("./icons/keypanel-512.png"), "Service worker cache must be versioned and include PWA icons");
assert.ok(cs.includes('2027.01.02-pomodoro-visualizer-1'), "Windows Companion build identifier must match the PWA-enabled Web App");
console.log("Chrome PWA install checks passed.");

assert.ok(js.includes("Chrome blocks insecure WebSockets from HTTPS pages") && js.includes("Authenticated WSS support is required"), "HTTPS-installed PWA must explain the current Companion transport limitation");

assert.ok(html.includes('id="standby-apply"'), "Standby settings must have an explicit Apply button");
assert.ok(html.includes('id="standby-fit"') && html.includes('value="contain"') && html.includes('value="fill"'), "Standby artwork must offer no-clipping fit and stretch modes");
assert.ok(js.includes("function applyStandbyFit()") && js.includes("style.objectFit=fit"), "Image and video sizing must apply the selected fit mode");
assert.ok(js.includes('localStorage.setItem("keypanel-standby-fit",fit)') && js.includes('$("#standby-apply").addEventListener("click"'), "Standby settings must be committed explicitly by Apply");

assert.ok(html.includes('<option>Drawing Tools</option>'),"Drawing Tools profile must be selectable");
assert.ok(html.indexOf('id="visualizer-canvas"')<html.indexOf('id="track-title"'),"Live spectrum must appear above track title");
assert.ok(!html.includes('id="album-art"'),"Old album icon box must be removed");
for(const mode of ["scope","radial","blocks","columns"])assert.ok(html.includes('value="'+mode+'"'),"Additional Winamp-style visualizer "+mode+" must be selectable");
assert.ok(html.includes('id="equalizer-canvas"')&&js.includes("function drawEqualizer"),"Live ten-band equalizer must replace the former spectrum position");

assert.ok(!js.includes('#album-art'),"Media state updates must not reference the removed album-art box");

assert.ok(!js.includes('#album-art'),"Visualizer selector must not reference removed album art");
assert.ok(html.includes('id="arrange-global"'), "Global arrange mode must be available");
assert.ok(js.includes("keypanel-order:"), "Control order must persist per surface");
assert.ok(js.includes("setArrangeMode(!arrangeMode)"), "Arrange mode must toggle");
assert.ok(js.includes('$(".macro-grid,.numpad,.player-controls,.monitor-grid,.browser-actions,.mouse-buttons,.mouse-page-controls,.volume-row").forEach'), "Global Arrange must iterate all supported control surfaces rather than a single querySelector result");
assert.ok(js.includes("longPressTimer=setTimeout"), "Touchpad long press must trigger right click");
assert.ok(js.includes("touchDistance()") && js.includes("sendZoomWheel(dir)"), "Touchpad pinch must send zoom gestures");
assert.ok(!html.includes('id="zoom-in"') && !html.includes('id="zoom-out"') && !html.includes("touchpad-gestures"), "Remove the zoom button strip from Mouse UI");
assert.ok(js.includes('command:"Ctrl+Shift+N"') && js.includes('label:"Brush"'), "Drawing profile must contain tool shortcuts rather than app launchers");
assert.ok(js.includes("arrangeLongTimer=setTimeout"), "Touch users must be able to long-press and drag controls to rearrange them");
assert.ok(html.includes('id="deck-icons-only"') && html.includes('id="apps-icons-only"'),"Deck and Apps must each offer an Icons only display option");
assert.ok(html.includes('id="apps-search"') && js.includes('$("#apps-search").addEventListener("input"'),"Apps must provide live search filtering");
assert.ok(html.includes('id="app-profile-select"') && html.includes('id="app-profile-create"') && html.includes('id="app-profile-app-list"'),"Apps must support user-defined app profiles with selectable app visibility");
assert.ok(js.includes('keypanel-app-profiles') && js.includes('function saveAppProfile()') && js.includes('const allowed=Array.isArray(appProfiles[activeAppProfile])'),"Custom app profile selections must persist and filter visible apps");
assert.ok(js.includes('$(".macro-grid,.numpad,.player-controls,.monitor-grid,.browser-actions,.mouse-buttons,.mouse-page-controls,.volume-row").forEach'),"Global Arrange must use querySelectorAll for multiple control surfaces");
assert.ok(js.includes('$("[data-view]").forEach(button=>button.addEventListener("click"'),"Every section navigation control must receive a direct click handler");
assert.ok(js.includes('keypanel-icons-only') && js.includes('function applyIconOnly(kind)'),"Icons-only display preferences must persist independently for Deck and Apps");
assert.ok(js.includes('function applicationIcon(name)') && js.includes('/firefox|mozilla/') && js.includes('/command prompt|cmd[.]exe|^cmd$/'),"Installed apps must receive recognizable application-specific icons");
assert.ok(js.includes('applicationIcon(m.app||m.label)'),"Control Space app-launch tiles must use application-specific icons");
assert.ok(!html.includes('class="touchpad-gestures"') && !js.includes('$("#zoom-in")'),"Mouse view must not show zoom controls");

assert.ok(html.includes('id="mouse-macros-edit"'),"Mousepad must offer an Arrange / Edit mode for its shortcut icons");
assert.ok(html.includes('id="macro-size"') && html.includes('value="large"') && html.includes('value="xl"'),"Mousepad macro editor must offer multiple tile sizes");
assert.ok(js.includes("function moveSurfaceMacro(target,from,to)") && js.includes("mouseMacrosEditMode"),"Mousepad macro icons must be reorderable and editable");
assert.ok(js.includes('size-"+(m.size||"normal")') && js.includes('$("#macro-size").value=m.size||"normal"'),"Mousepad macro tile sizes must persist and restore");
assert.ok(css.includes(".surface-macro.size-large") && css.includes(".surface-macro.size-xl"),"Mousepad macro icons must support larger tile and icon sizes");

assert.ok(html.includes('value="pomodoro"') && html.includes('id="pomodoro-start"'),"Media Center must offer a Pomodoro visualization with timer controls");
assert.ok(js.includes("function drawPomodoro") && js.includes("function startPomodoro"),"Pomodoro must render a timer visualization and support countdown");
assert.ok(js.includes('send({type:"media",action:"stop"})'),"Pomodoro completion must send a stop command to Windows media");
assert.ok(cs.includes('"stop" => 0xB2') && cs.includes('await session.TryStopAsync()'),"Windows Companion must support an explicit media stop action");
assert.ok(html.includes('id="visualizer-expand"') && css.includes("body.visualizer-fullscreen #visualizer-canvas"),"Media visualization must expand to full-screen phone view");
assert.ok(js.includes("if(mediaIsPlaying){resetIdle();return}"),"Active music playback must suppress standby while visualization is available");

assert.ok(html.includes('id="media-panel"'), "Media Center playback panel must have its stable container ID");
assert.ok((cs.match(/var session = manager\.GetCurrentSession\(\)/g)||[]).length===2, "Media commands and metadata must prioritize Windows current media session, including background or paused sessions");
assert.ok(cs.includes("return Native.Media(fallbackKey)"), "Media controls must retain system-wide multimedia-key fallback when a player does not expose GSMTC controls");

assert.ok(js.includes('mode==="media"&&image.src?"block":"none"'), "Uploaded stills must be hidden whenever a built-in standby scene is selected");
assert.ok(js.includes('mode==="media"&&video.src?"block":"none"'), "Uploaded videos must be hidden whenever a built-in standby scene is selected");
assert.ok(js.includes('(localStorage.getItem("keypanel-standby-mode")||"clock")==="media")await applyLibraryAnimation'), "Syncing the shared library must not override a selected built-in standby scene");
assert.ok(js.includes('id&&(localStorage.getItem("keypanel-standby-mode")||"clock")==="media"'), "Cached uploaded media must only restore when media-only standby is selected");
