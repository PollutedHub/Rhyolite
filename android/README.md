# Rhyolite Remote (Android)

The phone companion for Rhyolite. Pair it once with the PC's LAN address and pairing code (Rhyolite →
Options → Device linking → "Rhyolite Remote (Android)", with "Let devices on my Wi-Fi connect" on).
After that:

- **Accounts** — every saved account with its avatar, grouped like on the PC. Launch one, long-press
  to pick several, or launch the whole group. Pick the game (the PC's current pick, main menu, a saved
  game or any place ID) and, if more than one Roblox is installed, which version.
- **Launched** — what's running on the PC right now: account, game, uptime, RAM / CPU / GPU, and a
  button to close it.

No Roblox or executor runs on the phone. It only talks to Rhyolite's `/control` socket on the PC
over local Wi-Fi (`desktop/Core/Remote.cs`); avatars and updates come from the phone's own internet.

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
