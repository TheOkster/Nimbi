#!/usr/bin/env bash
set -euo pipefail

PROJECT_ROOT="$(cd "$(dirname "$0")/.." && pwd -P)"
ARCH="$(uname -m)"
case "$ARCH" in
  arm64) RID="osx-arm64" ;;
  x86_64) RID="osx-x64" ;;
  *) echo "Unsupported macOS architecture: $ARCH" >&2; exit 1 ;;
esac

ARTIFACTS="$PROJECT_ROOT/artifacts"
mkdir -p "$ARTIFACTS"
STAGING="$(mktemp -d "$ARTIFACTS/.macos-build.XXXXXX")"
trap 'rm -rf -- "$STAGING"' EXIT
PUBLISH_DIR="$STAGING/publish"
APP="$ARTIFACTS/Nimbi.app"
STAGED_APP="$STAGING/Nimbi.app"
CONTENTS="$STAGED_APP/Contents"

npm --prefix "$PROJECT_ROOT/web" run build
dotnet publish "$PROJECT_ROOT/src/Nimbi.Desktop/Nimbi.Desktop.csproj" \
  --configuration Release \
  --runtime "$RID" \
  --self-contained true \
  --output "$PUBLISH_DIR" \
  -p:NimbiSkipWebBuild=true

mkdir -p "$CONTENTS/MacOS" "$CONTENTS/Resources"
cp -R "$PUBLISH_DIR/." "$CONTENTS/MacOS/"
cp "$PROJECT_ROOT/src/Nimbi.Desktop/Assets/Nimbi.icns" "$CONTENTS/Resources/Nimbi.icns"

cat > "$CONTENTS/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key><string>en</string>
  <key>CFBundleDisplayName</key><string>Nimbi</string>
  <key>CFBundleExecutable</key><string>Nimbi</string>
  <key>CFBundleIconFile</key><string>Nimbi</string>
  <key>CFBundleIdentifier</key><string>app.nimbi.desktop</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundleName</key><string>Nimbi</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

chmod +x "$CONTENTS/MacOS/Nimbi"
# Sign native code inside out. The app executable is signed with the outer app
# bundle; nested Mach-O code and bundles get signatures before that step.
SIGNING_IDENTITY="${NIMBI_SIGNING_IDENTITY:--}"
if [[ "$SIGNING_IDENTITY" =~ ^[[:xdigit:]]{40}$ ]]; then
  IDENTITY_NAME="$(security find-identity -v -p codesigning | awk -v fingerprint="$SIGNING_IDENTITY" '
    tolower($2) == tolower(fingerprint) {
      identity = $0
      sub(/^[[:space:]]*[0-9]+\)[[:space:]]*[[:xdigit:]]+[[:space:]]*"/, "", identity)
      sub(/"$/, "", identity)
      print identity
      exit
    }
  ')"
  if [[ -z "$IDENTITY_NAME" ]]; then
    echo "No valid code-signing identity matches fingerprint $SIGNING_IDENTITY." >&2
    exit 1
  fi
  SIGNING_IDENTITY="$IDENTITY_NAME"
fi
while IFS= read -r -d '' native; do
  [[ "$native" == "$CONTENTS/MacOS/Nimbi" ]] && continue
  if file -b "$native" | grep -q 'Mach-O'; then
    codesign --force --sign "$SIGNING_IDENTITY" "$native"
  fi
done < <(find "$CONTENTS" -type f -print0)

# .NET assemblies are generic code objects rather than Mach-O binaries. Sign
# them individually so deep strict verification can validate the whole bundle.
while IFS= read -r -d '' assembly; do
  codesign --force --sign "$SIGNING_IDENTITY" "$assembly"
done < <(find "$CONTENTS" -type f -name '*.dll' -print0)

while IFS= read -r -d '' nested_bundle; do
  codesign --force --sign "$SIGNING_IDENTITY" "$nested_bundle"
done < <(find "$CONTENTS" -depth -type d \
  \( -name '*.app' -o -name '*.appex' -o -name '*.framework' -o -name '*.xpc' -o -name '*.bundle' -o -name '*.plugin' \) \
  -print0)

codesign --force --deep --sign "$SIGNING_IDENTITY" "$STAGED_APP"
codesign --verify --deep --strict "$STAGED_APP"
rm -rf -- "$APP"
mv "$STAGED_APP" "$APP"

echo "Built $APP"
echo "Open it with: open \"$APP\""
