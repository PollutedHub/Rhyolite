#!/bin/sh
# Builds dist/RhyoliteLoader.exe and writes version.json for the auto updater.
# Usage: ./release.sh 1.2.0 "what changed"
# Set Version in update.go to the same number first.
set -e
cd "$(dirname "$0")"
VERSION="$1"
NOTES="${2:-}"
grep -q "var Version = \"$VERSION\"" update.go || { echo "update.go Version isn't $VERSION"; exit 1; }
mkdir -p dist
GOOS=windows GOARCH=amd64 CGO_ENABLED=0 go build -trimpath -ldflags "-H windowsgui -s -w" -o dist/RhyoliteLoader.exe .
SHA=$(sha256sum dist/RhyoliteLoader.exe | cut -d' ' -f1)
# RhyoliteLoader's Discord application ID (Rich Presence), if there is one
DISCORD=$(cat discord-app-id.txt 2>/dev/null | tr -dc '0-9')
cat > version.json <<JSON
{
  "version": "$VERSION",
  "url": "https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/loader/dist/RhyoliteLoader.exe",
  "sha256": "$SHA",
  "notes": "$NOTES",
  "discordAppId": "$DISCORD"
}
JSON
echo "Built $VERSION ($SHA)"
