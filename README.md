# Purr Kitchen

[![Build & Release APK](https://github.com/Mo7sen007/purr-kitchen/actions/workflows/release.yml/badge.svg)](https://github.com/Mo7sen007/purr-kitchen/actions/workflows/release.yml)
[![Latest release](https://img.shields.io/github/v/release/Mo7sen007/purr-kitchen)](https://github.com/Mo7sen007/purr-kitchen/releases/latest)

**Download the Android APK:** grab the `*-debug.apk` asset from the
[latest GitHub Release](https://github.com/Mo7sen007/purr-kitchen/releases/latest)
and sideload it — see [`docs/PHONE_INSTALL.md`](docs/PHONE_INSTALL.md).
Tags (`v*`) build+release automatically via GitHub Actions
(`.github/workflows/release.yml`); manual runs upload a workflow artifact.
Releases are debug-signed for easy sideloading (see PHONE_INSTALL caveats).

A cozy focus/study game for Android (portrait): pick a focus timer, stay in
the app while your avatar cooks for the cats, and finish to earn Kibbles,
food stock, streaks and visitors. Leave too long and that session's food is
lost. Pressing the power button never counts against you.

Built with **Godot 4.8 (Mono/C#)** — chosen because the editor on this machine
is Godot Mono; the design is engine-portable (pure C# core, no Godot types in
gameplay logic). Renderer: GL Compatibility (mobile-friendly, 60 fps target),
720×1280 portrait, stretched with `canvas_items`.

> **Orientation is locked to portrait** everywhere: viewport 720×1280,
> `display/window/handheld/orientation = portrait` in `project.godot`, and the
> Android manifest gets `portrait` from that setting. Don't rotate the phone
> expecting a landscape layout — there isn't one, by design.

## Quick start (desktop/editor)

Requirements: Godot **4.8 mono** editor, .NET **10** SDK (Godot 4.8 targets
`net10.0`) — GitHub Actions sets this up for you (see the Android build
section). Locally, any working .NET 10 SDK on PATH works; e.g. on this Arch
machine (system `dotnet` is SDK 11 without a matching runtime):

```bash
export PATH=/tmp/opencode/dotnet10:$PATH   # local SDK 10 install
godot-mono --path .          # open in editor, or:
godot-mono --path . --rendering-driver opengl3   # run directly
```

Headless logic tests (20 tests: timer, economy, save, streaks, cats, grid,
shop, quests, data loading):

```bash
godot-mono --headless --path . -- --run-tests   # expect: ALL TESTS PASSED
```

Visual QA screenshots (windowed, Xvfb or a real display):

```bash
xvfb-run -a godot-mono --path . --rendering-driver opengl3 -- \
  --screenshot=/tmp/home.png --screen=home        # home|picker|session|catalog|shop|edit|quests|settings
xvfb-run -a godot-mono --path . --rendering-driver opengl3 -- \
  --screenshot=/tmp/result.png --screen=session --fast   # debug fast-complete
```

## Android build

1. Install export templates for **4.8.stable.mono**
   (Editor → Manage Export Templates, or unzip
   `Godot_v4.8-stable_mono_export_templates.tpz` from the godotengine
   4.8-stable GitHub release into `~/.local/share/godot/export_templates/4.8.stable.mono/`).
2. Point the editor at your SDK/JDK/keystore (Editor Settings → Export →
   Android): SDK path `~/Android/Sdk`, debug keystore
   `~/.android/debug.keystore` (user `androiddebugkey`, password `android`),
   Java via `JAVA_HOME`. Android 10+ (API 29) min; arm64 (+x86_64 emulator).
3. (For exact power-button detection) install the Android build template and
   copy the plugin in — see [`android-plugin/README.md`](android-plugin/README.md).
CI does exactly this on every `v*` tag (Java 21, .NET 10, Android SDK 36,
Godot 4.8 mono + cached templates, headless tests gate, APK badging checks) —
see `.github/workflows/release.yml`. Locally:
4. Export the **Android** preset (`export_presets.cfg`, portrait, package
   `com.purrkitchen.focus` — change before release):
   Editor → Export, or headless:
   ```bash
   godot-mono --headless --path . --export-debug Android build/purr-kitchen-debug.apk
   ```
   Verify portrait on the APK:
   `aapt2 dump xmltree build/purr-kitchen-debug.apk AndroidManifest.xml | grep screenOrientation`
   (build-tools `aapt2`), expect `portrait`.

Permissions: **none by default** (offline-first). Optional, explained in-app:
keep-screen-on during cooking; `POST_NOTIFICATIONS` only for the optional
"food ready" alert; `READ_PHONE_STATE` only for the call exemption;
screen pinning (strict mode) via plugin `startLockTask`.

## How the game plays

- Home shows the 3D room: avatar, kitchen, visiting cats, currencies.
- **Start Cooking** → presets 25/45/60/90 + custom slider 10–180 min,
  expected reward + recipe shown first.
- During cooking the countdown uses a **monotonic clock**
  (Android `elapsedRealtime` equivalent): changing the device clock cannot
  skip it. Leaving the app starts a configurable grace period (default 5 s);
  **power-button screen-off is always exempt**. Incoming calls / notification
  peeks are exempt toggles. Expired grace = session failed, streak breaks,
  that session's rewards are discarded (earlier progress is untouched).
  A "Give Up" button (with confirmation) fails it immediately.
  If the app is killed or the device reboots mid-session, the session is
  failed on next launch (persisted active-session marker).
- Completing cooks a recipe scaled by duration + kitchen tier, earns Kibbles
  (long-session/streak/kitchen/perk multipliers), adds food stock, extends
  the day streak, progresses daily quests / weekly goal / achievements, and
  attracts cats. Food stock decays in real time (1 unit ≈ 8 cat-hours);
  hungry cats drift away gently — one loyal cat always stays, and departed
  cats remain in the Cat Book and can return.
- Spend Kibbles/Sparkles in the Shop: furniture, décor, beds, toys,
  wallpapers/floors, outfits, Kitchen/House tiers, Golden Whisk perk.
  **Edit Room** places/moves/rotates/removes furniture on a snap grid
  (nudge buttons or tap furniture in 3D). 13 cat types incl. the legendary Liya (4 rarities,
  personalities, comfort items) in the Cat Book.

## Architecture

```
src/Core/      Pure C# game rules (no Godot types): clocks, timer state
               machine, economy, streaks/quests/achievements, cat logic,
               atomic save (tmp→bak→rename), GameService orchestrator.
src/World/     3D diorama: orbit camera, kitchen/avatar cooking animation,
               cat actors (wander/wait/eat), placed furniture, edit ghost.
src/UI/        All screens (code-built controls), palette ThemeFactory.
src/Platform/  Focus/screen classification, keep-screen-on, plugin bridge.
src/Audio/     Synthesized SFX (no audio files). src/Tests/ headless tests.
data/game.json All balance numbers (economy, cats, items, achievements,
               quests) — edit freely; built-in C# defaults mirror it.
android-plugin/ Java plugin source for exact screen-off detection etc.
assets/models/ Selected CC0 GLBs only (see ASSET_CREDITS.md).
3d_assets/     Original Kenney source packs (.gdignore'd — not imported).
```

Save file: `user://save.json` (+ `.bak`), written atomically; the DTO carries
a `Version` for future cloud/migration. Settings,:grace seconds, exemptions,
strict mode, sound, reduced motion are in-game.

Debug menu (dev builds only, in More → Settings): grant currency, spawn cat,
fast-complete session, reset save.

## Milestone test checklist

1. **Setup/theme/shell** — run tests + `--screen=home` screenshot; portrait.
2. **Timer/fail detection** — logic tests cover grace/screen-off/call/clock;
   on device: start 25 min, Home → return <5 s (resumes), >5 s (fails),
   power button for 30 s (no fail), change device clock (no effect),
   kill app mid-session → relaunch shows interrupted notice.
3. **Save/economy** — tests cover atomic save, backup recovery, rewards;
   force-quit mid-play and relaunch: progress intact, session failed.
4. **3D/cooking** — `--screen=session` screenshot: chop→stir→plate phases,
   steam, cats waiting; finish → cats eat at bowls.
5. **Cats/catalog** — complete sessions: food stock rises, second cat joins;
   let stock hit 0 for days: cats trickle away (never the last loyal one),
   Cat Book keeps discovered entries.
6. **Edit/shop/upgrades** — buy chair → Edit Room → place/nudge/rotate/remove;
   wallpaper/floor/outfit apply instantly; kitchen T2 needs T1 first.
7. **Achievements/quests/streaks** — first completion unlocks *First Bake*
   (+2 Sparkles), streak day 1, daily quests progress/claim, weekly bar.
8. **Audio/polish/release** — clicks/success/fail/meow synthesized in-game;
   export debug APK per above and install on device/emulator.

Known limitations: the Java plugin is source-complete but must be compiled
via the installed Android build template (step 3 above) — without it,
screen-off detection falls back to Godot focus events. Avatar cooking uses
Kenney idle/attack clips + procedural tool motion (swap point:
`GameWorld.BuildAvatar`). Seasonal décor = monthly bunting colors.
