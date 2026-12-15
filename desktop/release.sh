#!/bin/sh
# Builds RhyoliteLoader (the C# app) for every system and writes desktop/version.json for its updater.
#   dist/RhyoliteLoader.exe                     Windows (x64)
#   dist/RhyoliteLoader-macOS-AppleSilicon.zip  macOS on M1 / M2 / M3 / M4 (RhyoliteLoader.app)
#   dist/RhyoliteLoader-macOS-Intel.zip         macOS on Intel Macs
#   dist/RhyoliteLoader-Linux-x64.tar.gz        Linux on PCs (any distro)
#   dist/RhyoliteLoader-Linux-ARM64.tar.gz      Linux on ARM
# Usage: ./release.sh 2.0.1 "what changed"   (set Version in App.cs to the same number first)
# Then commit, run ./pin.sh, commit and push again.
set -e
cd "$(dirname "$0")"
VERSION="$1"
NOTES="${2:-}"
grep -q "Version = \"$VERSION\"" App.cs || { echo "App.cs Version isn't $VERSION"; exit 1; }
export PATH="$PATH:$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1
mkdir -p dist
RAW="https://raw.githubusercontent.com/PollutedHub/Rhyolite/refs/heads/main/desktop/dist"
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT

pub() { # rid [more options] -> $TMP/<rid>/
  R="$1"; shift
  dotnet publish -c Release -r "$R" --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:PublishReadyToRun=true -o "$TMP/$R" "$@" >/dev/null
}

# Windows: the program's icon and name (Task Manager, Explorer) go into the host first, since the SDK
# only does that itself when building on Windows
# (the host must be the exact .NET version this build uses: a newer one from another project in the
# NuGet cache gives a program that won't start, so the update closes the app and nothing reopens)
dotnet restore -r win-x64 -p:SelfContained=true >/dev/null
HOSTVER=$(python3 -c "import json;a=json.load(open('obj/project.assets.json'));print(next(d['version'].strip('[]').split(',')[0].strip() for f in a['project']['frameworks'].values() for d in f.get('downloadDependencies',[]) if d['name']=='Microsoft.NETCore.App.Host.win-x64'))")
HOST="$HOME/.nuget/packages/microsoft.netcore.app.host.win-x64/$HOSTVER/runtimes/win-x64/native/singlefilehost.exe"
[ -f "$HOST" ] || { echo "No Windows host $HOSTVER at $HOST"; exit 1; }
echo "Windows host: .NET $HOSTVER"
python3 windows/set_resources.py "$HOST" "$TMP/singlefilehost.exe" Assets/logo.ico "$VERSION" Rhyolite
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:PublishReadyToRun=true -p:SingleFileHostSourcePath="$TMP/singlefilehost.exe" -o "$TMP/win-x64" >/dev/null
cp "$TMP/win-x64/RhyoliteLoader.exe" dist/RhyoliteLoader.exe
strings -el dist/RhyoliteLoader.exe | grep -q "^$HOSTVER @Commit" || { echo "RhyoliteLoader.exe isn't on the .NET $HOSTVER host"; exit 1; }

# Linux: the program (and any libraries next to it) in a .tar.gz
linux() { # arch name
  pub "linux-$1"
  tar -C "$TMP/linux-$1" -czf "dist/RhyoliteLoader-Linux-$2.tar.gz" --owner=0 --group=0 .
}
# Linux builds only with LINUX=1 (each release is big, and they're committed to the repo)
if [ "$LINUX" = 1 ]; then linux x64 x64; linux arm64 ARM64; fi

# macOS: RhyoliteLoader.app, signed ad hoc (macOS won't run an unsigned arm64 program)
mac() { # arch name
  pub "osx-$1" -p:IncludeAllContentForSelfExtract=true # one file (the libraries inside it too)
  APP="$TMP/mac-$1/RhyoliteLoader.app"
  mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
  cp "$TMP/osx-$1/"* "$APP/Contents/MacOS/"
  python3 macos/adhoc_sign.py "$APP/Contents/MacOS/RhyoliteLoader" RhyoliteLoader
  sed "s/__VERSION__/$VERSION/g" macos/Info.plist > "$APP/Contents/Info.plist"
  cp macos/RhyoliteLoader.icns "$APP/Contents/Resources/RhyoliteLoader.icns"
  python3 - "$TMP/mac-$1" "dist/RhyoliteLoader-macOS-$2.zip" <<'PY'
import os, sys, zipfile
root, out = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for dirpath, dirs, files in sorted(os.walk(root)):
        dirs.sort()
        for name in sorted(files):
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, root)
            info = zipfile.ZipInfo(rel, (2026, 1, 1, 0, 0, 0))
            mode = 0o755 if os.access(path, os.X_OK) else 0o644
            info.external_attr = (0o100000 | mode) << 16  # keep it runnable
            info.compress_type = zipfile.ZIP_DEFLATED
            with open(path, "rb") as f:
                z.writestr(info, f.read())
PY
}
mac arm64 AppleSilicon
mac x64 Intel

sum() { sha256sum "dist/$1" | cut -d' ' -f1; }
# The updater downloads copies named after their contents (GitHub caches files for a few minutes, so a
# fixed name can still give the previous version right after a release; a new name never can).
rm -f dist/u-*
pin() { # file -> its pinned copy's name
  H=$(sum "$1" | cut -c1-12)
  N="u-$H-$1"
  cp "dist/$1" "dist/$N"
  echo "$N"
}
EXE=$(pin RhyoliteLoader.exe)
MA=$(pin RhyoliteLoader-macOS-AppleSilicon.zip)
MI=$(pin RhyoliteLoader-macOS-Intel.zip)
LINUXJSON=""
if [ "$LINUX" = 1 ]; then
  LX=$(pin RhyoliteLoader-Linux-x64.tar.gz)
  LA=$(pin RhyoliteLoader-Linux-ARM64.tar.gz)
  LINUXJSON=",
    \"linux-x64\": { \"url\": \"$RAW/$LX\", \"sha256\": \"$(sum $LX)\", \"kind\": \"tar.gz\" },
    \"linux-arm64\": { \"url\": \"$RAW/$LA\", \"sha256\": \"$(sum $LA)\", \"kind\": \"tar.gz\" }"
fi
DISCORD=$(cat ../loader/discord-app-id.txt 2>/dev/null | tr -dc '0-9')
# BETA=1 ./release.sh 2.6.1 "notes" (numbers only; the next normal release can reuse or pass it): a testers' build (version-beta.json; only "Beta updates" apps get it)
MANIFEST=version.json; [ "$BETA" = 1 ] && MANIFEST=version-beta.json
# the What's new list (changelog.json): this version's notes on top (BETA builds aren't listed)
if [ "$BETA" != 1 ] && command -v python3 >/dev/null; then
  python3 - "$VERSION" "$NOTES" <<'PY'
import json, sys, datetime
v, notes = sys.argv[1], sys.argv[2]
try: log = json.load(open("changelog.json"))
except Exception: log = []
log = [e for e in log if e.get("version") != v]
items = [x.strip() for x in notes.replace(";", ",").split(",") if x.strip()] if notes else []
log.insert(0, {"version": v, "date": datetime.date.today().isoformat(), "items": items})
json.dump(log[:60], open("changelog.json", "w"), indent=2, ensure_ascii=False)
PY
fi
cat > $MANIFEST <<JSON
{
  "version": "$VERSION",
  "notes": "$NOTES",
  "discordAppId": "$DISCORD",
  "downloads": {
    "win-x64": { "url": "$RAW/$EXE", "sha256": "$(sum $EXE)", "kind": "exe" },
    "osx-arm64": { "url": "$RAW/$MA", "sha256": "$(sum $MA)", "kind": "zip" },
    "osx-x64": { "url": "$RAW/$MI", "sha256": "$(sum $MI)", "kind": "zip" }$LINUXJSON
  }
}
JSON
echo "Built $VERSION"
ls -la dist
