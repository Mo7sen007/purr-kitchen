#!/usr/bin/env python3
"""Inject the PurrKitchenAndroid v2 plugin registration into the Android
build template manifest (local builds).

Usage:
    python3 tools/patch_android_plugin_manifest.py [path/to/android/build]

Idempotent: running it twice does not duplicate the <meta-data> block.
The app manifest lives at <build>/src/main/AndroidManifest.xml and is the
template Godot installs; variant manifests (src/debug, src/release) are
generated per export and merged with it by Gradle.
"""
import sys
from pathlib import Path

META = (
    '        <meta-data\n'
    '            android:name="org.godotengine.plugin.v2.PurrKitchenAndroid"\n'
    '            android:value="org.godotengine.plugin.android.purrkitchen.PurrKitchenAndroid" />\n'
)

def patch(manifest: Path) -> bool:
    text = manifest.read_text()
    if "org.godotengine.plugin.v2.PurrKitchenAndroid" in text:
        print(f"already patched: {manifest}")
        return False
    marker = "</application>"
    if marker not in text:
        raise SystemExit(f"no <application> element in {manifest}")
    # insert before the closing application tag (keeps Godot's own attributes)
    text = text.replace(marker, META + "    " + marker, 1)
    manifest.write_text(text)
    print(f"patched: {manifest}")
    return True

def main() -> None:
    build = Path(sys.argv[1] if len(sys.argv) > 1 else "android/build")
    manifest = build / "src/main/AndroidManifest.xml"
    if not manifest.exists():
        raise SystemExit(
            f"{manifest} not found. Install the Android build template first "
            "(Godot: Project > Install Android Build Template, or run an export once)."
        )
    patch(manifest)

if __name__ == "__main__":
    main()
