# Get Purr Kitchen onto your phone

The game is **portrait-only** and needs **Android 10 (API 29) or newer**.
No account, no internet, no Play Store needed — it's a debug APK you sideload.

## Option 0 — download from GitHub Releases (easiest)

1. Open https://github.com/Mo7sen007/purr-kitchen/releases/latest
2. Download the `purr-kitchen-<version>-debug.apk` asset (+ optional `sha256sums.txt` to verify).
3. Continue with Option A below (allow installs → Install → open Purr Kitchen).

## Option A — sideload the APK (fastest)

1. Copy `build/purr-kitchen-debug.apk` to your phone
   (USB cable, `adb push`, Syncthing, e-mail to yourself, whatever you use).
2. On the phone, open the APK from Files/Downloads.
3. Android will ask to allow installs from that source
   (Chrome/Files → "Allow from this source"). Tap **Install**.
   - On some Samsung/Xiaomi builds: Settings → Apps → Special access →
     Install unknown apps → enable for Files/Chrome first.
4. Open **Purr Kitchen** from the launcher. It locks to portrait.
5. First launch shows a 3-page welcome; then you're in the kitchen with
   60 Kibbles, a starter cat (Miso), and furniture to arrange.

Updates: install the newer APK over the old one — your save lives in the
app's private storage (`save.json`) and is kept on upgrade installs.
Uninstalling deletes the save.

## Option B — USB debugging + adb

1. Phone: Settings → About → tap Build number 7× → Developer options →
   **USB debugging** on. Plug in, accept the RSA prompt.
2. From the project folder:
   ```bash
   adb install -r build/purr-kitchen-debug.apk
   adb shell am start -W -n com.purrkitchen.focus/com.godot.game.GodotAppLauncher
   adb logcat | grep -i godot   # if it misbehaves
   ```
3. Playtest the focus rules (see README checklist): Home-button grace,
   power-button exemption, clock-change trick, kill-app recovery.

## Option C — build it yourself

See the **Android build** section in `../README.md`
(templates → SDK/JDK/keystore → optional plugin → Export).

## Troubleshooting

- *"App not installed / parse error"* → your Android is older than API 29,
  or a previous build with a different signature is installed — uninstall
  the old Purr Kitchen first, then install.
- *Black screen on launch* → grab `adb logcat` (Option B step 2) and send
  the Godot lines; most likely a GPU/`gl_compatibility` device quirk.
- *Rotated/shrunk window* → the game is portrait-locked; if your launcher
  forces rotation, enable Rotation Lock — the game itself never rotates.
- *Session failed when I locked the phone* → that's the power-button case
  and should NOT happen with the Android plugin installed
  (`android-plugin/README.md`); without the plugin, Godot-only builds can
  misclassify screen-off as leaving. Tell me if you see this.
