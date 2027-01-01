package com.archonline.keypanel

import android.net.Uri
import android.os.Bundle
import android.os.Build
import coil.ImageLoader
import coil.decode.GifDecoder
import coil.decode.ImageDecoderDecoder
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.clickable
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage
import androidx.compose.ui.platform.LocalContext
import android.widget.Toast
import org.json.JSONObject

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent { KeyPanelApp() }
    }
}
private enum class Panel(val label: String) { DECK("Home"), NUMPAD("Numpad"), CALC("Calc"), MOUSE("Mouse"), MEDIA("Media"), MONITOR("Monitor"), STANDBY("Standby"), SETTINGS("Settings") }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun KeyPanelApp() {
    val connection = remember { CompanionConnection() }
    var pcAddress by remember { mutableStateOf("") }
    var pairingPin by remember { mutableStateOf("") }
    var certificatePin by remember { mutableStateOf("") }
    var connected by remember { mutableStateOf(false) }
    var page by remember { mutableStateOf(Panel.DECK) }
    var image by remember { mutableStateOf<Uri?>(null) }
    var status by remember { mutableStateOf("Windows companion not connected") }
    var display by remember { mutableStateOf("0") }
    var stored by remember { mutableStateOf<Double?>(null) }
    var op by remember { mutableStateOf<String?>(null) }
    var fresh by remember { mutableStateOf(false) }
    var standbyActive by remember { mutableStateOf(false) }
    var lightTheme by remember { mutableStateOf(false) }
    val context = LocalContext.current
    val imageLoader = remember { ImageLoader.Builder(context).components { if (Build.VERSION.SDK_INT >= 28) add(ImageDecoderDecoder.Factory()) else add(GifDecoder.Factory()) }.build() }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> image = uri; if (uri != null) runCatching { context.contentResolver.takePersistableUriPermission(uri, android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION) } }
    MaterialTheme(colorScheme = if (lightTheme) lightColorScheme(primary = Color(0xFF5B50C8)) else darkColorScheme(primary = Color(0xFF8B7CFF), secondary = Color(0xFF40C9E8), background = Color(0xFF0B0D18), surface = Color(0xFF15182A), surfaceVariant = Color(0xFF22263D))) {
    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        topBar = {
            Surface(color = MaterialTheme.colorScheme.background, tonalElevation = 0.dp) {
                Row(Modifier.fillMaxWidth().padding(horizontal = 18.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Surface(shape = RoundedCornerShape(15.dp), color = MaterialTheme.colorScheme.primaryContainer, modifier = Modifier.size(44.dp)) {
                        Box(contentAlignment = Alignment.Center) { Icon(Icons.Default.DashboardCustomize, null, tint = MaterialTheme.colorScheme.primary, modifier = Modifier.size(25.dp)) }
                    }
                    Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text("KeyPanel", style = MaterialTheme.typography.titleLarge)
                        Text("YOUR DESKTOP, REMOTELY", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, letterSpacing = 1.2.sp)
                    }
                    Surface(shape = RoundedCornerShape(50), color = if (connected) Color(0xFF153D35) else MaterialTheme.colorScheme.surfaceVariant) {
                        Row(Modifier.padding(horizontal = 11.dp, vertical = 7.dp), verticalAlignment = Alignment.CenterVertically) {
                            Box(Modifier.size(7.dp).background(if (connected) Color(0xFF4ADE80) else MaterialTheme.colorScheme.onSurfaceVariant, RoundedCornerShape(50)))
                            Spacer(Modifier.width(7.dp))
                            Text(if (connected) "ONLINE" else "OFFLINE", style = MaterialTheme.typography.labelSmall, color = if (connected) Color(0xFF86EFAC) else MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
        },
        bottomBar = {
            NavigationBar(windowInsets = NavigationBarDefaults.windowInsets, containerColor = MaterialTheme.colorScheme.surface) {
                val destinations = listOf(
                    Triple(Panel.DECK, Icons.Default.Home, "Home"),
                    Triple(Panel.NUMPAD, Icons.Default.Dialpad, "Numpad"),
                    Triple(Panel.MOUSE, Icons.Default.Mouse, "Mouse"),
                    Triple(Panel.MEDIA, Icons.Default.PlayCircle, "Media"),
                    Triple(Panel.SETTINGS, Icons.Default.GridView, "More")
                )
                destinations.forEach { (destination, icon, label) ->
                    NavigationBarItem(
                        selected = if (destination == Panel.SETTINGS) page in listOf(Panel.SETTINGS, Panel.CALC, Panel.MONITOR, Panel.STANDBY) else page == destination,
                        onClick = { page = destination },
                        icon = { Icon(icon, contentDescription = label) },
                        label = { Text(label, fontSize = 10.sp) }
                    )
                }
            }
        }
    ) { inset ->
        Column(Modifier.fillMaxSize().padding(inset).padding(horizontal = 16.dp, vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            if (page == Panel.DECK || page == Panel.SETTINGS) {
            Card(shape = RoundedCornerShape(22.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface), elevation = CardDefaults.cardElevation(defaultElevation = 2.dp)) {
                Column(Modifier.fillMaxWidth().padding(15.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Surface(shape = RoundedCornerShape(12.dp), color = if (connected) Color(0xFF174638) else MaterialTheme.colorScheme.surfaceVariant, modifier = Modifier.size(38.dp)) {
                            Box(contentAlignment = Alignment.Center) { Icon(if (connected) Icons.Default.Wifi else Icons.Default.WifiOff, null, tint = if (connected) Color(0xFF6EE7B7) else MaterialTheme.colorScheme.onSurfaceVariant) }
                        }
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Text(if (connected) "PC connected" else "Connect to your PC", style = MaterialTheme.typography.titleSmall)
                            Text(status, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        Icon(Icons.Default.ChevronRight, null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    if (!connected) {
                        OutlinedTextField(pcAddress, { pcAddress = it }, label = { Text("Windows PC IP address") }, placeholder = { Text("192.168.254.196") }, singleLine = true, shape = RoundedCornerShape(14.dp), modifier = Modifier.fillMaxWidth())
                        OutlinedTextField(pairingPin, { pairingPin = it.filter(Char::isDigit).take(6) }, label = { Text("Pairing PIN") }, placeholder = { Text("Enter the six-digit PIN shown on Windows") }, singleLine = true, shape = RoundedCornerShape(14.dp), modifier = Modifier.fillMaxWidth())
                        OutlinedTextField(certificatePin, { certificatePin = it.trim() }, label = { Text("TLS certificate fingerprint") }, placeholder = { Text("sha256/… copied from Windows Companion") }, singleLine = true, shape = RoundedCornerShape(14.dp), modifier = Modifier.fillMaxWidth())
                        Text("KeyPanel verifies the Windows certificate before sending your pairing PIN. A fingerprint mismatch blocks the connection.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        Button(onClick = {
                            status = "Connecting to Windows…"
                            connected = false
                            connection.connect(pcAddress, pairingPin, certificatePin) { message ->
                                connected = connection.connected
                                status = if (connection.connected) "Connected to Windows" else message
                            }
                        }, enabled = pcAddress.isNotBlank() && pairingPin.length == 6 && certificatePin.startsWith("sha256/"), shape = RoundedCornerShape(13.dp), modifier = Modifier.fillMaxWidth().height(48.dp)) {
                            Icon(Icons.Default.Link, null); Spacer(Modifier.width(8.dp)); Text("Connect to Windows")
                        }
                    } else {
                        OutlinedButton(onClick = { connection.disconnect(); connected = false; status = "Disconnected" }, modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(13.dp)) {
                            Icon(Icons.Default.LinkOff, null); Spacer(Modifier.width(8.dp)); Text("Disconnect")
                        }
                    }
                }
            }
            }
            when (page) {
                Panel.DECK -> {
                    Column(verticalArrangement = Arrangement.spacedBy(5.dp)) {
                        Text("Good to have you here", style = MaterialTheme.typography.headlineMedium)
                        Text("Your PC control center", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    Card(shape = RoundedCornerShape(22.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)) {
                        Column(Modifier.fillMaxWidth().padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Column(Modifier.weight(1f)) {
                                    Text("DESKTOP STATUS", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.primary, letterSpacing = 1.3.sp)
                                    Text(if (connected) "Your PC is ready" else "Connect your Windows PC", style = MaterialTheme.typography.titleLarge)
                                    Text(if (connected) "KeyPanel is paired and ready for commands." else "Pair once to use your phone as a control deck.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                }
                                Surface(shape = RoundedCornerShape(18.dp), color = if (connected) Color(0xFF153D35) else MaterialTheme.colorScheme.surfaceVariant, modifier = Modifier.size(54.dp)) {
                                    Box(contentAlignment = Alignment.Center) { Icon(if (connected) Icons.Default.Computer else Icons.Default.Laptop, null, tint = if (connected) Color(0xFF86EFAC) else MaterialTheme.colorScheme.primary, modifier = Modifier.size(28.dp)) }
                                }
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                Surface(Modifier.weight(1f), shape = RoundedCornerShape(12.dp), color = MaterialTheme.colorScheme.surfaceVariant) {
                                    Column(Modifier.padding(11.dp)) { Text("CONNECTION", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant); Text(if (connected) "Online" else "Offline", style = MaterialTheme.typography.titleSmall, color = if (connected) Color(0xFF4ADE80) else MaterialTheme.colorScheme.onSurface) }
                                }
                                Surface(Modifier.weight(1f), shape = RoundedCornerShape(12.dp), color = MaterialTheme.colorScheme.surfaceVariant) {
                                    Column(Modifier.padding(11.dp)) { Text("COMPANION", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant); Text("Port 8765", style = MaterialTheme.typography.titleSmall) }
                                }
                            }
                            if (!connected) Button(onClick = { page = Panel.SETTINGS }, modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(13.dp)) { Icon(Icons.Default.AddLink, null); Spacer(Modifier.width(8.dp)); Text("Set up connection") }
                        }
                    }
                    Card(shape = RoundedCornerShape(20.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer)) {
                        Row(Modifier.fillMaxWidth().padding(15.dp), verticalAlignment = Alignment.CenterVertically) {
                            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(5.dp)) {
                                Text("MAKE IT YOURS", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.primary, letterSpacing = 1.1.sp)
                                Text("Personalize your standby screen", style = MaterialTheme.typography.titleSmall, color = MaterialTheme.colorScheme.onPrimaryContainer)
                                Text("Use your favorite photo or animated GIF.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.75f))
                                TextButton(onClick = { page = Panel.STANDBY }, contentPadding = PaddingValues(0.dp)) { Text("Customize display  →") }
                            }
                            Icon(Icons.Default.Wallpaper, null, modifier = Modifier.size(42.dp), tint = MaterialTheme.colorScheme.primary)
                        }
                    }
                    if (image != null) AsyncImage(model = image, contentDescription = "Selected image", modifier = Modifier.fillMaxWidth().height(190.dp))
                    else Surface(Modifier.fillMaxWidth().height(190.dp), shape = RoundedCornerShape(16.dp), color = MaterialTheme.colorScheme.surfaceVariant) { Box(contentAlignment = Alignment.Center) { Text("Choose an image for your deck") } }
                    Text("MACRO DECK", style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.onSurfaceVariant, letterSpacing = 1.5.sp)
                    val actions = listOf(
                        Triple("Lock PC", "Secure desktop", Icons.Default.Lock),
                        Triple("Task Manager", "Processes & performance", Icons.Default.MonitorHeart),
                        Triple("File Explorer", "Browse files", Icons.Default.FolderOpen),
                        Triple("Notepad", "Quick notes", Icons.Default.EditNote),
                        Triple("Calculator", "Open calculator", Icons.Default.Calculate),
                        Triple("Paint", "Open drawing app", Icons.Default.Palette)
                    )
                    LazyVerticalGrid(columns = GridCells.Fixed(2), verticalArrangement = Arrangement.spacedBy(12.dp), horizontalArrangement = Arrangement.spacedBy(12.dp), modifier = Modifier.weight(1f)) {
                        items(actions) { item ->
                            Card(
                                onClick = {
                                    if (!connected) status = "Not connected to Windows"
                                    else {
                                        val command = when (item.first) {
                                            "Lock PC" -> JSONObject().put("type", "pc.lock")
                                            "Task Manager" -> JSONObject().put("type", "pc.taskManager")
                                            "File Explorer" -> JSONObject().put("type", "pc.explorer")
                                            else -> JSONObject().put("type", "app.launch").put("app", item.first.lowercase())
                                        }
                                        connection.send(command)
                                    }
                                },
                                modifier = Modifier.height(112.dp),
                                shape = RoundedCornerShape(20.dp),
                                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface),
                                elevation = CardDefaults.cardElevation(defaultElevation = 5.dp, pressedElevation = 1.dp)
                            ) {
                                Column(Modifier.fillMaxSize().padding(14.dp), verticalArrangement = Arrangement.SpaceBetween) {
                                    Surface(shape = RoundedCornerShape(12.dp), color = MaterialTheme.colorScheme.primaryContainer, modifier = Modifier.size(40.dp)) {
                                        Box(contentAlignment = Alignment.Center) { Icon(item.third, null, tint = MaterialTheme.colorScheme.primary) }
                                    }
                                    Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                        Text(item.first, style = MaterialTheme.typography.titleSmall)
                                        Text(item.second, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                    }
                                }
                            }
                        }
                    }
                }
                Panel.NUMPAD -> {
                    Text("VIRTUAL NUMPAD", style = MaterialTheme.typography.titleMedium)
                    Text("Numeric keypad layout. Sending keys to Windows requires the companion connection.")
                    val keys = listOf("Num Lock", "/", "*", "-", "7", "8", "9", "+", "4", "5", "6", "Enter", "1", "2", "3", "0", ".", "Backspace")
                    LazyVerticalGrid(columns = GridCells.Fixed(3), verticalArrangement = Arrangement.spacedBy(8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) { items(keys) { key -> FilledTonalButton(onClick = { if (connected) connection.send(JSONObject().put("type","key.tap").put("key",key)) else status = "Not connected to Windows" }, modifier = Modifier.height(58.dp)) { Text(key) } } }
                }
                Panel.CALC -> {
                    Text("CALCULATOR", style = MaterialTheme.typography.titleMedium)
                    Surface(color = MaterialTheme.colorScheme.surfaceVariant, shape = RoundedCornerShape(14.dp)) { Text(display, Modifier.fillMaxWidth().padding(20.dp), fontSize = 34.sp) }
                    val keys = listOf("C", "±", "%", "÷", "7", "8", "9", "×", "4", "5", "6", "−", "1", "2", "3", "+", "0", ".", "=")
                    LazyVerticalGrid(columns = GridCells.Fixed(4), verticalArrangement = Arrangement.spacedBy(7.dp), horizontalArrangement = Arrangement.spacedBy(7.dp)) {
                        items(keys) { key -> FilledTonalButton(onClick = {
                            when (key) {
                                "C" -> { display = "0"; stored = null; op = null; fresh = false }
                                "±" -> display = ((display.toDoubleOrNull() ?: 0.0) * -1).toString()
                                "%" -> display = ((display.toDoubleOrNull() ?: 0.0) / 100).toString()
                                "+", "−", "×", "÷" -> { stored = display.toDoubleOrNull(); op = key; fresh = true }
                                "=" -> { val a = stored; val b = display.toDoubleOrNull() ?: 0.0; val result = if (a == null) b else when(op) { "+" -> a+b; "−" -> a-b; "×" -> a*b; "÷" -> if (b == 0.0) Double.NaN else a/b; else -> b }; display = if (result.isNaN()) "Error" else result.toString().removeSuffix(".0"); stored = null; op = null; fresh = true }
                                "." -> if (!display.contains(".")) display = if (fresh) "0." else display + "."
                                else -> display = if (fresh || display == "0" || display == "Error") key else display + key
                            }
                            if (key !in listOf("+", "−", "×", "÷", "=")) fresh = false
                        }, modifier = Modifier.height(56.dp)) { Text(key) } }
                    }
                }
                Panel.MOUSE -> {
                    Text("MOUSE SIMULATION", style = MaterialTheme.typography.titleMedium)
                    Surface(Modifier.weight(1f).fillMaxWidth(), color = MaterialTheme.colorScheme.surfaceVariant, shape = RoundedCornerShape(18.dp)) {
                        Box(Modifier.fillMaxSize().pointerInput(Unit) { detectDragGestures { change, drag -> change.consume(); if (connected) connection.send(JSONObject().put("type","mouse.move").put("dx",drag.x.toInt()).put("dy",drag.y.toInt())) else status = "Not connected to Windows" } }, contentAlignment = Alignment.Center) { Text("Touch and drag to move pointer — tap surface for left click") }
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { listOf("Left click", "Right click", "Scroll").forEach { Button(onClick = { if (connected) { if (it == "Scroll") connection.send(JSONObject().put("type","mouse.scroll").put("delta",-120)) else connection.send(JSONObject().put("type","mouse.click").put("button",if (it == "Right click") "right" else "left")) } else status = "Not connected to Windows" }, modifier = Modifier.weight(1f)) { Text(it) } } }
                }
                Panel.MEDIA -> {
                    Text("MEDIA CENTER", style = MaterialTheme.typography.headlineMedium)
                    Card(Modifier.fillMaxWidth(), shape = RoundedCornerShape(22.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)) {
                    Column(Modifier.fillMaxWidth().padding(18.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Surface(shape = RoundedCornerShape(14.dp), color = MaterialTheme.colorScheme.primaryContainer, modifier = Modifier.size(48.dp)) { Box(contentAlignment = Alignment.Center) { Icon(Icons.Default.GraphicEq, null, tint = MaterialTheme.colorScheme.primary) } }
                        Spacer(Modifier.width(12.dp))
                        Column { Text("Playback controls", style = MaterialTheme.typography.titleMedium); Text("Control audio on your PC", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                    }
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly) {
                        IconButton(onClick = { if (connected) connection.send(JSONObject().put("type","media").put("action","previous")) else status = "Not connected to Windows" }) { Icon(Icons.Default.SkipPrevious, "Previous") }
                        FilledIconButton(onClick = { if (connected) connection.send(JSONObject().put("type","media").put("action","playPause")) else status = "Not connected to Windows" }) { Icon(Icons.Default.PlayArrow, "Play/Pause") }
                        IconButton(onClick = { if (connected) connection.send(JSONObject().put("type","media").put("action","next")) else status = "Not connected to Windows" }) { Icon(Icons.Default.SkipNext, "Next") }
                    }
                    var volume by remember { mutableFloatStateOf(0.5f) }
                    Row(verticalAlignment = Alignment.CenterVertically) { Icon(Icons.Default.VolumeDown, null); Slider(volume, { next -> val previous = volume; volume = next; if (connected && kotlin.math.abs(next - previous) >= 0.015f) connection.send(JSONObject().put("type","media").put("action",if (next > previous) "volumeUp" else "volumeDown")) else if (!connected) status = "Not connected to Windows" }, Modifier.weight(1f)); Icon(Icons.Default.VolumeUp, null) }
                    OutlinedButton(onClick = { if (connected) connection.send(JSONObject().put("type","media").put("action","mute")) else status = "Not connected to Windows" }, modifier = Modifier.fillMaxWidth()) { Icon(Icons.Default.VolumeOff, null); Text(" Mute") }
                    }
                    }
                }
                Panel.STANDBY -> {
                    Text("STANDBY DISPLAY", style = MaterialTheme.typography.headlineSmall)
                    Text("Choose a JPEG/JPG photo or an animated GIF to display when KeyPanel is idle.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Button(onClick = { picker.launch(arrayOf("image/jpeg", "image/png", "image/gif")) }, modifier = Modifier.fillMaxWidth()) { Icon(Icons.Default.AddPhotoAlternate, null); Text(if (image == null) " Choose standby image" else " Replace standby image") }
                    Card(Modifier.fillMaxWidth().weight(1f), colors = CardDefaults.cardColors(containerColor = Color(0xFF111426))) { Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { if (image != null) AsyncImage(model = image, imageLoader = imageLoader, contentDescription = "Standby image preview", modifier = Modifier.fillMaxSize()) else Column(horizontalAlignment = Alignment.CenterHorizontally) { Icon(Icons.Default.Wallpaper, null, tint = Color(0xFF8B7CFF), modifier = Modifier.size(52.dp)); Text("Your standby preview", color = Color.White); Text("GIF animations play here", color = Color.LightGray, style = MaterialTheme.typography.bodySmall) } } }
                    Button(onClick = { if (image == null) picker.launch(arrayOf("image/jpeg", "image/png", "image/gif")) else standbyActive = true }, modifier = Modifier.fillMaxWidth()) { Icon(Icons.Default.Fullscreen, null); Text(" Enter Full-screen Standby") }
                    Text("Tap anywhere on the full-screen display to return to KeyPanel.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                Panel.SETTINGS -> {
                    Text("More", style = MaterialTheme.typography.headlineMedium)
                    Text("Tools, display and app preferences", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    val moreItems = listOf(
                        Triple("Calculator", "Quick calculations", Icons.Default.Calculate),
                        Triple("System monitor", "CPU, GPU and memory status", Icons.Default.MonitorHeart),
                        Triple("Standby display", "Choose a photo or animated GIF", Icons.Default.Wallpaper),
                        Triple("Settings", "Appearance and connection", Icons.Default.Settings)
                    )
                    moreItems.forEachIndexed { index, item ->
                        Card(onClick = { page = when (index) { 0 -> Panel.CALC; 1 -> Panel.MONITOR; 2 -> Panel.STANDBY; else -> Panel.SETTINGS } }, modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(17.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surface)) {
                            Row(Modifier.fillMaxWidth().padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
                                Surface(shape = RoundedCornerShape(12.dp), color = MaterialTheme.colorScheme.primaryContainer, modifier = Modifier.size(44.dp)) { Box(contentAlignment = Alignment.Center) { Icon(item.third, null, tint = MaterialTheme.colorScheme.primary) } }
                                Spacer(Modifier.width(13.dp))
                                Column(Modifier.weight(1f)) { Text(item.first, style = MaterialTheme.typography.titleSmall); Text(item.second, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                                Icon(Icons.Default.ChevronRight, null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                    Card(Modifier.fillMaxWidth(), shape = RoundedCornerShape(17.dp)) {
                        Row(Modifier.fillMaxWidth().padding(16.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween) {
                            Column(Modifier.weight(1f)) { Text("Light appearance"); Text("Switch between dark and light themes.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                            Switch(checked = lightTheme, onCheckedChange = { lightTheme = it })
                        }
                    }
                }
                Panel.MONITOR -> {
                    Text("WINDOWS SYSTEM MONITOR", style = MaterialTheme.typography.titleMedium)
                    Text("Live readings appear after the Windows companion is connected.")
                    listOf("CPU usage", "GPU usage", "Memory (RAM)", "Network", "Power / Battery").forEach { metric -> Card(Modifier.fillMaxWidth()) { Row(Modifier.fillMaxWidth().padding(16.dp), horizontalArrangement = Arrangement.SpaceBetween) { Text(metric); Text("Waiting for PC", color = MaterialTheme.colorScheme.onSurfaceVariant) } } }
                    Text("GPU metrics depend on Windows driver and hardware support.", style = MaterialTheme.typography.bodySmall)
                }
                else -> { Text("Select a control from the navigation bar.") }
            }
        }
    }
    if (standbyActive && image != null) {
        Dialog(onDismissRequest = { standbyActive = false }, properties = DialogProperties(usePlatformDefaultWidth = false)) {
            Box(Modifier.fillMaxSize().background(Color.Black).clickable { standbyActive = false }, contentAlignment = Alignment.Center) {
                AsyncImage(model = image, imageLoader = imageLoader, contentDescription = "Full-screen standby display", modifier = Modifier.fillMaxSize())
                Text("Tap to exit", Modifier.align(Alignment.BottomCenter).padding(24.dp), color = Color.White.copy(alpha = 0.7f))
            }
        }
    }
    }
}
