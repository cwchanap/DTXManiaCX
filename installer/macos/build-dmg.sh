#!/usr/bin/env bash
# Builds a DTXMania.app bundle and packages it into a DMG.
#
# Usage:
#   build-dmg.sh <publish_dir> <version> <ico_path> <output_dir>
#
# The publish output already contains the canonical default skin at System/
# (Theme.ini, Graphics/, Sounds/); this script moves it from Contents/MacOS to
# Contents/Resources/System, where the game's bundled-skin lookup expects it.
#
# Produces:
#   <output_dir>/DTXMania.app
#   <output_dir>/DTXMania-<version>-arm64.dmg   (macOS only, via hdiutil)

set -euo pipefail

if [[ "$#" -ne 4 ]]; then
    echo "Usage: $0 <publish_dir> <version> <ico_path> <output_dir>" >&2
    exit 2
fi

PUBLISH_DIR="$1"
VERSION="$2"
ICO_PATH="$3"
OUTPUT_DIR="$4"

APP_NAME="DTXMania"
EXEC_NAME="DTXMania.Game.Mac"
APP_BUNDLE="$OUTPUT_DIR/$APP_NAME.app"
CONTENTS_DIR="$APP_BUNDLE/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# Fresh bundle
rm -rf "$APP_BUNDLE"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR"

# Copy published output (executable, dlls, runtime, Content) into MacOS/
cp -R "$PUBLISH_DIR/." "$MACOS_DIR/"

# Content/ (the font .xnb files) must stay beside the executable in Contents/MacOS:
# BaseGame.ContentRootDirectory roots fonts at AppContext.BaseDirectory. Do not move
# it into Contents/Resources (e.g. when reworking for notarization); see #279. Fail
# closed on the default font: it is ManagedFont's last fallback, so without it the
# app renders no text at all.
if [[ ! -s "$MACOS_DIR/Content/NotoSerifJP.xnb" ]]; then
    echo "error: publish output is missing Content/NotoSerifJP.xnb, the default font (expected $MACOS_DIR/Content/NotoSerifJP.xnb)" >&2
    exit 1
fi

# Default skin — the publish output ships System/ next to the executable, but
# the game's ResourceManager resolves the bundled skin at Contents/Resources/System
# (a read-only fallback when the writable app-data System skin is missing
# assets). Move it there so the app has exactly one skin copy and no
# Contents/MacOS/System. Fail closed: publish always supplies System/, so a
# missing or incomplete one is a packaging regression, not an optional state.
if [[ ! -d "$MACOS_DIR/System" ]]; then
    echo "error: publish output is missing System/ (expected $MACOS_DIR/System)" >&2
    exit 1
fi
mv "$MACOS_DIR/System" "$RESOURCES_DIR/System"
for required in Theme.ini Graphics Sounds; do
    if [[ ! -e "$RESOURCES_DIR/System/$required" ]]; then
        echo "error: bundled skin is incomplete (missing Contents/Resources/System/$required)" >&2
        exit 1
    fi
done
if [[ -e "$MACOS_DIR/System" ]]; then
    echo "error: duplicate skin copy left at Contents/MacOS/System" >&2
    exit 1
fi

# Convert ICO to icns (best-effort). iconutil needs an .iconset of sized PNGs;
# we scale the ICO with sips into the standard sizes. Fall back to copying the
# ICO verbatim if iconutil/sips is unavailable (e.g. on non-macOS test runners)
# or if iconutil rejects the iconset (e.g. the ICO's max embedded size is too
# small to produce the 512x512 entries iconutil requires).
#
# ICON_FILE tracks the filename that actually lands in Resources/ so the
# rendered Info.plist's CFBundleIconFile always references a real file.
ICON_FILE="$APP_NAME.ico"
ICNS_PATH="$RESOURCES_DIR/$APP_NAME.icns"
if command -v iconutil >/dev/null 2>&1 && command -v sips >/dev/null 2>&1; then
    ICONSET_DIR="$OUTPUT_DIR/$APP_NAME.iconset"
    rm -rf "$ICONSET_DIR"
    mkdir -p "$ICONSET_DIR"
    # sips reads ICO input but preserves ICO format on output even when the
    # destination has a .png suffix (warning: "Output file suffix should be
    # ico"), producing files iconutil rejects. It also cannot upscale beyond
    # the ICO's largest embedded entry, so 512px and @2x entries go missing.
    # Convert the ICO to a real PNG first; sips then upscales that PNG to fill
    # the standard iconset sizes (16–512 + Retina @2x).
    SOURCE_PNG="$ICONSET_DIR/_source.png"
    if sips -s format png "$ICO_PATH" --out "$SOURCE_PNG" >/dev/null 2>&1; then
        for size in 16 32 128 256 512; do
            sips -z "$size" "$size" "$SOURCE_PNG" --out "$ICONSET_DIR/icon_${size}x${size}.png" >/dev/null 2>&1 || true
            double=$((size * 2))
            sips -z "$double" "$double" "$SOURCE_PNG" --out "$ICONSET_DIR/icon_${size}x${size}@2x.png" >/dev/null 2>&1 || true
        done
        rm -f "$SOURCE_PNG"
        if iconutil -c icns "$ICONSET_DIR" -o "$ICNS_PATH" >/dev/null 2>&1; then
            ICON_FILE="$APP_NAME.icns"
        else
            cp "$ICO_PATH" "$RESOURCES_DIR/$APP_NAME.ico"
        fi
    else
        cp "$ICO_PATH" "$RESOURCES_DIR/$APP_NAME.ico"
    fi
    rm -rf "$ICONSET_DIR"
else
    cp "$ICO_PATH" "$RESOURCES_DIR/$APP_NAME.ico"
fi

# Render Info.plist from template (substitute __APP_VERSION__ and __APP_ICON__).
# __APP_ICON__ is the basename of the icon file actually placed in Resources/,
# so CFBundleIconFile never references a missing file.
sed -e "s/__APP_VERSION__/$VERSION/g" \
    -e "s/__APP_ICON__/$ICON_FILE/g" \
    "$SCRIPT_DIR/Info.plist.template" > "$CONTENTS_DIR/Info.plist"

# Make the apphost stub executable
if [[ -f "$MACOS_DIR/$EXEC_NAME" ]]; then
    chmod +x "$MACOS_DIR/$EXEC_NAME"
fi

# Ad-hoc codesign (no Apple Developer ID). Gatekeeper still warns on first
# launch — users right-click → Open, or run xattr -dr com.apple.quarantine.
# Failures are non-fatal (a bad sign shouldn't block a developer build).
# --deep is deprecated by Apple for notarization submissions, but this is
# ad-hoc signing only (no Developer ID, no notarytool), so --deep is fine
# here and avoids having to sign each nested bundle manually.
if command -v codesign >/dev/null 2>&1; then
    codesign --force --deep --sign - "$APP_BUNDLE" >/dev/null 2>&1 || true
fi

# Build the DMG (macOS only). On other platforms the bundle is still produced;
# the test asserts bundle structure without requiring a DMG.
DMG_PATH="$OUTPUT_DIR/$APP_NAME-$VERSION-arm64.dmg"
DMG_BUILT=false
if command -v hdiutil >/dev/null 2>&1; then
    rm -f "$DMG_PATH"
    STAGING="$OUTPUT_DIR/dmg-staging"
    rm -rf "$STAGING"
    # Clean up staging on any exit (including hdiutil failure under set -e)
    # so a failed build doesn't leave a partial dmg-staging/ behind.
    trap 'rm -rf "$STAGING"' EXIT
    mkdir -p "$STAGING"
    cp -R "$APP_BUNDLE" "$STAGING/"
    # /Applications symlink so users can drag-to-install.
    ln -s /Applications "$STAGING/Applications"
    hdiutil create -volname "$APP_NAME" \
        -srcfolder "$STAGING" \
        -fs HFS+ \
        -format UDZO \
        -imagekey zlib-level=9 \
        "$DMG_PATH" >/dev/null
    rm -rf "$STAGING"
    trap - EXIT
    DMG_BUILT=true
fi

if $DMG_BUILT; then
    echo "Built: $DMG_PATH"
else
    echo "Built: $APP_BUNDLE (DMG skipped — hdiutil unavailable on this platform)"
fi
