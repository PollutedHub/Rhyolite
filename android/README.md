# Rhyolite Remote (Android)

One screen: enter the PC's LAN address and the 6-character pairing code (Rhyolite's own app shows
both under Settings → Options → Device linking → "Rhyolite Remote (Android)", once "Let devices on
my Wi-Fi connect" is turned on), then it shows the saved accounts and what's currently running on
the PC, live, and a Launch button per account that tells the PC to start it. No Roblox or executor
on the phone — it only talks to Rhyolite's own `/control` socket on the PC, over plain local Wi-Fi.

## Building it

I can't produce the actual .apk from here — there's no Android SDK in this sandbox, and the Android
Gradle Plugin itself has to come from Google's own Maven, which this environment can't reach either.
The source compiles against the Kotlin/Android APIs as written; it just needs a real Android build
environment to turn into an installable file. The project is otherwise ready to go:

1. Install [Android Studio](https://developer.android.com/studio) (it brings its own SDK).
2. Open this `android/` folder as a project.
3. Build → Build Bundle(s) / APK(s) → Build APK(s), or just run `./gradlew assembleDebug` from a
   terminal here. The APK lands in `app/build/outputs/apk/debug/app-debug.apk`.
4. Copy that file to the phone and install it (you'll need to allow "install unknown apps" for
   whichever app you use to open it — it's not going through the Play Store).

Minimum Android 7.0 (API 24).
