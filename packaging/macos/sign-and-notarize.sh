#!/usr/bin/env bash
# Sign and notarize a "Virtual Path Core.app" bundle on macOS.
#
# Required environment variables:
#   MACOS_CERTIFICATE_P12          base64-encoded Developer ID Application .p12 certificate
#   MACOS_CERTIFICATE_PASSWORD     password for the .p12 archive
#   MACOS_SIGN_IDENTITY            exact codesign identity, e.g. "Developer ID Application: Name (TEAMID)"
#   APPLE_ID                       Apple ID email used for notarization
#   APPLE_TEAM_ID                  10-character Apple Developer Team ID
#   APPLE_APP_SPECIFIC_PASSWORD    app-specific password for notarytool
#
# Optional:
#   ENTITLEMENTS                   path to entitlements plist (defaults to entitlements.plist next to this script)
#
# Usage: packaging/macos/sign-and-notarize.sh "dist/Virtual Path Core.app" "dist/VirtualPathCore-0.2.0-macos-arm64.zip"
set -euo pipefail

APP="${1:?app bundle path required}"
ZIP="${2:?output zip path required}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ENTITLEMENTS="${ENTITLEMENTS:-$SCRIPT_DIR/entitlements.plist}"

: "${MACOS_CERTIFICATE_P12:?MACOS_CERTIFICATE_P12 is required}"
: "${MACOS_CERTIFICATE_PASSWORD:?MACOS_CERTIFICATE_PASSWORD is required}"
: "${MACOS_SIGN_IDENTITY:?MACOS_SIGN_IDENTITY is required}"
: "${APPLE_ID:?APPLE_ID is required}"
: "${APPLE_TEAM_ID:?APPLE_TEAM_ID is required}"
: "${APPLE_APP_SPECIFIC_PASSWORD:?APPLE_APP_SPECIFIC_PASSWORD is required}"

if [ ! -d "$APP" ]; then
  echo "App bundle not found: $APP" >&2
  exit 1
fi

KEYCHAIN="$RUNNER_TEMP/vpc-signing.keychain-db"
if [ -z "${RUNNER_TEMP:-}" ]; then
  KEYCHAIN="$(mktemp -d)/vpc-signing.keychain-db"
fi
CERT_FILE="$(mktemp).p12"
echo "$MACOS_CERTIFICATE_P12" | base64 --decode > "$CERT_FILE"

echo "==> Importing Developer ID certificate into a temporary keychain"
security create-keychain -p "vpc" "$KEYCHAIN"
security set-keychain-settings -lut 21600 "$KEYCHAIN"
security unlock-keychain -p "vpc" "$KEYCHAIN"
security import "$CERT_FILE" -P "$MACOS_CERTIFICATE_PASSWORD" -A -k "$KEYCHAIN" >/dev/null
security set-key-partition-list -S apple-tool:,apple: -s -k "vpc" "$KEYCHAIN" >/dev/null
rm -f "$CERT_FILE"

echo "==> Code signing $APP"
# Sign nested Mach-O binaries first, then the bundle itself, with hardened runtime + secure timestamp.
find "$APP/Contents/MacOS" -type f \( -perm -111 -o -name '*.dylib' \) -print0 |
  while IFS= read -r -d '' binary; do
    codesign --force --options runtime --timestamp --keychain "$KEYCHAIN" --sign "$MACOS_SIGN_IDENTITY" "$binary"
  done
codesign --force --options runtime --timestamp --keychain "$KEYCHAIN" \
  --entitlements "$ENTITLEMENTS" --sign "$MACOS_SIGN_IDENTITY" "$APP"
codesign --verify --deep --strict --verbose=2 "$APP"

echo "==> Creating archive for notarization: $ZIP"
mkdir -p "$(dirname "$ZIP")"
rm -f "$ZIP"
ditto -c -k --sequesterRsrc --keepParent "$APP" "$ZIP"

echo "==> Submitting to Apple notary service (this can take several minutes)"
xcrun notarytool submit "$ZIP" \
  --apple-id "$APPLE_ID" \
  --team-id "$APPLE_TEAM_ID" \
  --password "$APPLE_APP_SPECIFIC_PASSWORD" \
  --wait

echo "==> Stapling notarization ticket to $APP"
xcrun stapler staple "$APP"
xcrun stapler validate "$APP"

echo "==> Re-creating final zip with staples ticket: $ZIP"
rm -f "$ZIP"
ditto -c -k --sequesterRsrc --keepParent "$APP" "$ZIP"
ls -lh "$ZIP"
