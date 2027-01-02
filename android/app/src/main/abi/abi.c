/* An empty library whose only job is to be in the APK (jniLibs/<abi>/librhyolite_abi.so).
 *
 * The WebClient's libraries are ARM and downloaded later, so the APK had no native code and Android ran the app as
 * whatever the device is. On an x86 emulator with an ARM translator (MuMu, LDPlayer...) that is x86_64, and loading
 * the WebClient failed: "libSDL3.so is for EM_AARCH64 instead of EM_X86_64". With an arm64 library in the APK such a
 * device runs the app as arm64, through its translator. armeabi-v7a is there so 32-bit phones can still install the
 * remote. Nothing loads this file.
 *
 *   clang --target=aarch64-linux-android29 -shared -nostdlib -fuse-ld=lld -Wl,-z,max-page-size=16384 -s \
 *     -Wl,-soname,librhyolite_abi.so abi.c -o ../jniLibs/arm64-v8a/librhyolite_abi.so
 *   clang --target=armv7a-linux-androideabi26 -shared -nostdlib -fuse-ld=lld -s \
 *     -Wl,-soname,librhyolite_abi.so abi.c -o ../jniLibs/armeabi-v7a/librhyolite_abi.so
 */
int rhyolite_abi(void) { return 0; }
