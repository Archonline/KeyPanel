package com.archonline.keypanel

import android.net.Uri
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.layout.*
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

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent { MaterialTheme(colorScheme = darkColorScheme()) { KeyPanelApp() } }
    }
}
private enum class Panel(val label: String) { DECK("Deck"), NUMPAD("Numpad"), CALC("Calculator"), MOUSE("Mouse"), MEDIA("Media"), MONITOR("Monitor") }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun KeyPanelApp() {
    var page by remember { mutableStateOf(Panel.DECK) }
    var image by remember { mutableStateOf<Uri?>(null) }
    var status by remember { mutableStateOf("Windows companion not connected") }
    var display by remember { mutableStateOf("0") }
    var stored by remember { mutableStateOf<Double?>(null) }
    var op by remember { mutableStateOf<String?>(null) }
    var fresh by remember { mutableStateOf(false) }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { image = it }
    Scaffold(
        topBar = { TopAppBar(title = { Text("KEYPANEL 2.0") }) },
        bottomBar = {
            NavigationBar {
                Panel.values().forEach { p ->
                    val icon = when (p) {
                        Panel.DECK -> Icons.Default.Dashboard
                        Panel.NUMPAD -> Icons.Default.Dialpad
                        Panel.CALC -> Icons.Default.Calculate
                        Panel.MOUSE -> Icons.Default.Mouse
                        Panel.MEDIA -> Icons.Default.PlayCircle
                        Panel.MONITOR -> Icons.Default.MonitorHeart
                    }
                    NavigationBarItem(selected = page == p, onClick = { page = p }, icon = { Icon(icon, p.label) }, label = { Text(p.label, fontSize = 9.sp) })
                }
            }
        }
    ) { inset ->
        Column(Modifier.fillMaxSize().padding(inset).padding(14.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Card { Row(Modifier.fillMaxWidth().padding(12.dp), verticalAlignment = Alignment.CenterVertically) { Icon(Icons.Default.LinkOff, null); Spacer(Modifier.width(8.dp)); Text(status, style = MaterialTheme.typography.bodySmall) } }
            when (page) {
                Panel.DECK -> {
                    Text("ACTION DECK", style = MaterialTheme.typography.titleMedium)
                    Button(onClick = { picker.launch(arrayOf("image/jpeg", "image/png", "image/gif")) }, modifier = Modifier.fillMaxWidth()) { Icon(Icons.Default.AddPhotoAlternate, null); Text(" Import JPG / PNG / GIF") }
                    if (image != null) AsyncImage(model = image, contentDescription = "Selected image", modifier = Modifier.fillMaxWidth().height(190.dp))
                    else Surface(Modifier.fillMaxWidth().height(190.dp), shape = RoundedCornerShape(16.dp), color = MaterialTheme.colorScheme.surfaceVariant) { Box(contentAlignment = Alignment.Center) { Text("Choose an image for your deck") } }
                    val actions = listOf("Desktop", "Browser", "Files", "Screenshot", "Volume +", "Mute")
                    LazyVerticalGrid(columns = GridCells.Fixed(2), verticalArrangement = Arrangement.spacedBy(8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) { items(actions) { FilledTonalButton(onClick = { status = "Shortcut selected: " + it + " (PC pairing pending)" }, modifier = Modifier.height(58.dp)) { Text(it) } } }
                }
                Panel.NUMPAD -> {
                    Text("VIRTUAL NUMPAD", style = MaterialTheme.typography.titleMedium)
                    Text("Numeric keypad layout. Sending keys to Windows requires the companion connection.")
                    val keys = listOf("Num Lock", "/", "*", "-", "7", "8", "9", "+", "4", "5", "6", "Enter", "1", "2", "3", "0", ".", "Backspace")
                    LazyVerticalGrid(columns = GridCells.Fixed(3), verticalArrangement = Arrangement.spacedBy(8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) { items(keys) { key -> FilledTonalButton(onClick = { status = "Numpad: " + key + " (local preview)" }, modifier = Modifier.height(58.dp)) { Text(key) } } }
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
                        Box(Modifier.fillMaxSize().pointerInput(Unit) { detectDragGestures { change, drag -> change.consume(); status = "Pointer gesture (" + drag.x.toInt() + ", " + drag.y.toInt() + ") — companion required" } }, contentAlignment = Alignment.Center) { Text("Touch and drag to move pointer\nTap surface for left click") }
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { listOf("Left click", "Right click", "Scroll").forEach { Button(onClick = { status = it + " — companion required" }, modifier = Modifier.weight(1f)) { Text(it) } } }
                }
                Panel.MEDIA -> {
                    Text("MEDIA CONTROLS", style = MaterialTheme.typography.titleMedium)
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly) {
                        IconButton(onClick = { status = "Previous track — companion required" }) { Icon(Icons.Default.SkipPrevious, "Previous") }
                        FilledIconButton(onClick = { status = "Play/Pause — companion required" }) { Icon(Icons.Default.PlayArrow, "Play/Pause") }
                        IconButton(onClick = { status = "Next track — companion required" }) { Icon(Icons.Default.SkipNext, "Next") }
                    }
                    var volume by remember { mutableFloatStateOf(0.5f) }
                    Row(verticalAlignment = Alignment.CenterVertically) { Icon(Icons.Default.VolumeDown, null); Slider(volume, { volume = it; status = "Volume " + (it * 100).toInt() + "% — companion required" }, Modifier.weight(1f)); Icon(Icons.Default.VolumeUp, null) }
                    OutlinedButton(onClick = { status = "Mute — companion required" }, modifier = Modifier.fillMaxWidth()) { Icon(Icons.Default.VolumeOff, null); Text(" Mute") }
                }
                Panel.MONITOR -> {
                    Text("WINDOWS SYSTEM MONITOR", style = MaterialTheme.typography.titleMedium)
                    Text("Live readings appear after the Windows companion is connected.")
                    listOf("CPU usage", "GPU usage", "Memory (RAM)", "Network", "Power / Battery").forEach { metric -> Card(Modifier.fillMaxWidth()) { Row(Modifier.fillMaxWidth().padding(16.dp), horizontalArrangement = Arrangement.SpaceBetween) { Text(metric); Text("Waiting for PC", color = MaterialTheme.colorScheme.onSurfaceVariant) } } }
                    Text("GPU metrics depend on Windows driver and hardware support.", style = MaterialTheme.typography.bodySmall)
                }
            }
        }
    }
}
