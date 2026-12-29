# KeyPanel 2.0

Local-first Android control-deck foundation.

## Build
Requires JDK 17, Android SDK 35, Gradle 8.9. Open the repository root in Android Studio and run the `android:app` configuration. Debug APK: `android/app/build/outputs/apk/debug/app-debug.apk`.

GitHub Actions builds the APK on pushes/PRs to `main`; download `keypanel-debug-apk` from the workflow Artifacts section.

## Included Android foundations
- JPG/PNG/GIF picker and preview
- Virtual numpad screen
- Local four-function calculator
- Mouse touch-surface UI
- Media-control UI
- CPU/GPU/RAM/network monitoring dashboard placeholders

Remote keyboard/mouse/media control and live Windows telemetry are NOT implemented yet. They require the paired Windows companion, secure transport, and protocol implementation. This commit is an initial buildable app foundation, not a completed remote-control product.
