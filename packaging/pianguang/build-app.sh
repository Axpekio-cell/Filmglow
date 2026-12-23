#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
HERE="$ROOT/packaging/pianguang"
[[ "$(uname -s):$(uname -m)" == Darwin:arm64 ]] || {
    echo "Filmglow 需要在 Apple 芯片 Mac 上构建。" >&2
    exit 1
}
DOTNET_BIN="${PIANGUANG_DOTNET:-dotnet}"
TARGET="${PIANGUANG_OUTPUT_ROOT:-$ROOT/publish/pianguang}"
VERSION="$(cat "$HERE/VERSION")"
PAYLOAD="$TARGET/payload"
APP="$TARGET/Filmglow.app"
CAMERA="$APP/Contents/Helpers/PianguangCamera.app"
mkdir -p "$TARGET"

if [[ -d "$PAYLOAD" && -n "$(ls -A "$PAYLOAD")" ]]; then
    echo "Use a fresh PIANGUANG_OUTPUT_ROOT to prevent stale files entering the release." >&2
    exit 1
fi
"$DOTNET_BIN" publish "$ROOT/src/OpenRevelare.Gui" -c Release -r osx-arm64 \
    --self-contained true -o "$PAYLOAD" -m:"${PIANGUANG_BUILD_JOBS:-3}" "$@"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources" \
         "$CAMERA/Contents/MacOS" "$CAMERA/Contents/Resources"
cp -pR "$PAYLOAD/." "$APP/Contents/MacOS/"
# AppKit can derive the application menu from the process before Avalonia loads.
mv "$APP/Contents/MacOS/OpenRevelare" "$APP/Contents/MacOS/Filmglow"
find "$APP/Contents/MacOS" -name '*.pdb' -delete
if find "$APP" -type f \( -iname '*.cube' -o -iname '*.ncproj' -o -iname '*.onnx' -o -iname '*.rw2' \) | grep -q .; then
    echo "Unexpected project, image, model or LUT in public build." >&2
    exit 1
fi

sed "s/@VERSION@/$VERSION/g" "$ROOT/packaging/macos/Info.plist.in" > "$APP/Contents/Info.plist"
plist="$APP/Contents/Info.plist"
/usr/libexec/PlistBuddy \
    -c 'Set :CFBundleExecutable Filmglow' \
    -c 'Set :CFBundleDocumentTypes:0:CFBundleTypeName Filmglow Project' \
    -c 'Set :UTExportedTypeDeclarations:0:UTTypeDescription Filmglow Project' \
    -c 'Set :CFBundleName Filmglow' \
    -c 'Set :CFBundleDisplayName Filmglow' \
    -c 'Set :CFBundleIdentifier local.pianguang.darkroom' \
    -c 'Set :CFBundleIconFile Filmglow' \
    -c 'Set :CFBundleDocumentTypes:0:LSHandlerRank Alternate' \
    -c 'Set :LSMinimumSystemVersion 14.0' \
    -c 'Set :NSHumanReadableCopyright Filmglow contributors. Based on Open-Revelare by Toshihiko-Lin and contributors. GPL-3.0-only' "$plist"
# Keep the original defaults domain, document UTI and project paths.
for locale in zh-Hans zh-Hant en ja; do
    dir="$APP/Contents/Resources/$locale.lproj"
    mkdir -p "$dir"
    case "$locale" in
        zh-*) label=片光; project=片光工程 ;;
        ja) label=Filmglow; project="Filmglow プロジェクト" ;;
        *) label=Filmglow; project="Filmglow Project" ;;
    esac
    printf '"CFBundleName" = "%s";\n"CFBundleDisplayName" = "%s";\n"Filmglow Project" = "%s";\n' \
        "$label" "$label" "$project" > "$dir/InfoPlist.strings"
    helper="$CAMERA/Contents/Resources/$locale.lproj"
    mkdir -p "$helper"
    case "$locale" in
        zh-*) camera="片光相机组件"; usage="连接松下相机进行实时取景、拍摄与传输。"; photos="从 USB 相机接收用户选定的拍摄文件。" ;;
        ja) camera="Filmglow カメラ"; usage="パナソニックのカメラに接続し、ライブビュー、撮影、転送を行います。"; photos="USB カメラから選択した写真を取り込みます。" ;;
        *) camera="Filmglow Camera"; usage="Connect to a Panasonic camera for live view, capture and transfer."; photos="Import selected photos from a USB camera." ;;
    esac
    printf '"CFBundleName" = "%s";\n"CFBundleDisplayName" = "%s";\n"NSCameraUsageDescription" = "%s";\n"NSPhotoLibraryUsageDescription" = "%s";\n' \
        "$camera" "$camera" "$usage" "$photos" > "$helper/InfoPlist.strings"
    plutil -lint "$dir/InfoPlist.strings" "$helper/InfoPlist.strings"
done
mkdir -p "$APP/Contents/Resources/LICENSES"
cp "$ROOT"/LICENSES/* "$APP/Contents/Resources/LICENSES/"
cp "$ROOT/LICENSE" "$ROOT/THIRD_PARTY_NOTICES.txt" "$ROOT/NOTICE.md" "$ROOT/src/OpenRevelare.Gui/Assets/pureneg/licenses.txt" "$APP/Contents/Resources/"
sed "s/@VERSION@/$VERSION/g" "$HERE/Camera-Info.plist" > "$CAMERA/Contents/Info.plist"
clang -fobjc-arc -mmacosx-version-min=14.0 -O -framework Foundation -framework ImageCaptureCore \
    -framework IOKit "$HERE/LumixCamera.m" -o "$CAMERA/Contents/MacOS/PianguangCamera"
"$CAMERA/Contents/MacOS/PianguangCamera" --self-test
python3 "$HERE/stage-pureneg.py" "$APP/Contents/Resources/PureNeg"
cp "$ROOT/src/OpenRevelare.Gui/Assets/icons/app-1024.png" "$TARGET/pianguang.png"
ICONS="$TARGET/Pianguang.iconset"
mkdir -p "$ICONS"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$TARGET/pianguang.png" --out "$ICONS/icon_${size}x${size}.png" >/dev/null
    double=$((2 * size))
    sips -z "$double" "$double" "$TARGET/pianguang.png" --out "$ICONS/icon_${size}x${size}@2x.png" >/dev/null
done
# Use the standard PNG-backed ICNS elements for each point size.
python3 "$HERE/make-icns.py" "$ICONS" "$APP/Contents/Resources/Filmglow.icns"
cp "$APP/Contents/Resources/Filmglow.icns" "$CAMERA/Contents/Resources/"

# Verify native dependencies individually without disturbing pinned LittleCMS hashes.
while IFS= read -r -d '' binary; do
    case "$(file -b "$binary")" in
        *Mach-O*) codesign -v "$binary" 2>/dev/null || codesign --force --sign - "$binary" ;;
    esac
done < <(find "$APP/Contents/MacOS" -type f ! -name Filmglow -print0)
codesign --force --sign - --options runtime --entitlements "$HERE/camera-entitlements.plist" "$CAMERA"
codesign --verify --strict "$CAMERA"
plutil -lint "$plist" "$CAMERA/Contents/Info.plist"
# The apphost resolves its entry assembly before looking for the bundled runtime.
# Keep that payload together, one level below Contents for the camera and dust helpers.
runtime="$APP/Contents/Runtime"
mkdir -p "$runtime"
for entry in "$APP/Contents/MacOS/"*; do
    [[ "${entry##*/}" == Filmglow ]] || mv "$entry" "$runtime/"
done
ln -s ../Runtime/OpenRevelare.dll "$APP/Contents/MacOS/OpenRevelare.dll"
codesign --force --sign - "$APP"
codesign --verify --deep --strict "$APP"
printf '%s\n' "$APP"
