# Rhyolite Remote (Android)

The phone companion for Rhyolite. Pair it once with the PC's LAN address and pairing code (Rhyolite →
Options → Device linking → "Rhyolite Remote (Android)", with "Let devices on my Wi-Fi connect" on).
After that:

- **Accounts** — every saved account with its avatar, grouped like on the PC. Launch one, long-press
  to pick several, or launch the whole group. Pick the game (the PC's current pick, main menu, a saved
  game or any place ID) and, if more than one Roblox is installed, which version.
- **Launched** — what's running on the PC right now: account, game, uptime, RAM / CPU / GPU, and a
  button to close it.

The remote itself runs no Roblox or executor on the phone. It only talks to Rhyolite's `/control` socket on the PC
over local Wi-Fi (`desktop/Core/Remote.cs`); avatars and updates come from the phone's own internet.

## Play on this phone (WebClient)

Roblox's WebClient running on the phone itself, no PC needed: **Play on this phone** on the connect
screen (or in the side menu once connected).

- **WebClient**: Install / Update / Remove. The client is not in the APK (~100 MB, changes with every
  Roblox update): it is `rhyoblox-android-arm64.zip` from rhyoblox's `android-latest` release
  (`librhyoblox.so`, `libSDL3.so`, `libwebgpu_dawn.so`, the asset list), unpacked into the app's files.
- **Accounts**: sign in on Roblox's own login page (a WebView; its cookies are wiped after) or paste a
  `.ROBLOSECURITY` cookie. Cookies are sealed with an Android Keystore key, so they are useless off the phone.
- **Play**: pick one or more accounts, a place ID (and optionally a server's job ID), Launch. Each game
  is its own window (one of four slots, each its own process and task): switch in Recents, or put two
  side by side in split screen. Back opens the game menu.
- **Running**: state (Loading / Joining / In game), fps, RAM, uptime; tap to open, log, stop.
- **Options**: memory saver (Off / Balanced / Max), render quality (100% = what Chrome draws on a phone),
  FPS cap, and keep running when switching apps (a notification keeps an off-screen game alive).

The game reports itself to Roblox the way Chrome on an Android phone does (mobile platform, touch
controls). Needs a 64-bit phone on Android 10+, with Vulkan. The game screens are SDL 3.2.10's Java
activity (`app/src/main/java/org/libsdl/app`, zlib licence), which must match the SDL the client was
built with.

## Getting it

Download `RhyoliteRemote.apk` from the [android release](https://github.com/PollutedHub/Rhyolite/releases/tag/android)
on the phone and install it (Android asks to allow installing from your browser/files app once).

## Updates

Every push that touches `android/` is built by `.github/workflows/android.yml` and published to that
same release, together with `update.json`. The app checks it when opened (and from the settings
sheet), downloads the new APK and hands it to Android's installer — no reinstalling by hand.

Published builds are all signed with one key, kept in the repo's Actions secrets
(`REMOTE_KEYSTORE` = the keystore as base64, `REMOTE_KEYSTORE_PASSWORD`), never in the repo, so each
update installs over the last (add them under Settings → Secrets and variables → Actions). A copy installed some other way (an Android Studio build) has a
different key and has to be uninstalled once first.

## Building it yourself

Open this `android/` folder in Android Studio and Run, or `./gradlew assembleRelease`.
Minimum Android 7.0 (API 24).
