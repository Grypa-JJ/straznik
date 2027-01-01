# Straznik for Android

The same cat on your phone: it shows what your apps can do, warns you about the tricks that banking trojans use, and cuts single apps off from the internet.

**This is the first version, tested on emulators only.** Nobody has used it on a real phone for longer yet. Please [tell us](https://github.com/Grypa-JJ/straznik/issues) how it works on yours.

**Straznik itself has no permission to use the internet.** You can check that in Android settings, in [AndroidManifest.xml](AndroidManifest.xml), or with `aapt2 dump permissions Straznik.apk`. So it cannot send anything to anybody. Everything it remembers stays on the phone.

## What it does

- **Holds new apps from outside a store.** An app installed from a file, a messenger or a computer has no internet until you agree.
- **Warns when an app can read your screen.** Most banking trojans work this way: they ask for the accessibility service, read codes and tap for you. If such an app is not from a store, Straznik first cuts it off and then asks you. It also warns about reading notifications, administrator rights and wireless debugging.
- **Cuts any app off from the internet** when you ask it to.
- **Has a card for every app:** where it came from, what it can do, whether it hides its icon or uses the name of another app, and, if you allow it, how much it sent in the last 7 days.
- **Writes down when the camera and microphone were used,** and warns when the camera works with the screen off.
- **Checks the phone:** security updates, screen lock, debugging.

English and Polish, light and dark.

## Install

1. Download `Straznik.apk` from the newest [release](https://github.com/Grypa-JJ/straznik/releases) whose name begins with "Straznik for Android". You need Android 8 or newer.
2. Open it on the phone and allow the installation from this source. Android may warn you, because the app is not from a store.
3. Tap **Start guarding**, then **Let me cut apps off** and agree to the VPN.

To be sure that the file was made from this source code, check it on a computer first: `gh attestation verify Straznik.apk --repo Grypa-JJ/straznik`. The file is signed on the computer of the author, because Android accepts updates only from the same key and that key should not lie on GitHub. After every release [GitHub builds the app again](../.github/workflows/android-release.yml) and confirms the published file only if everything inside is the same. The SHA-256 of the certificate is

`9c3a866de7550543bff4947a860f4848b5050bf5ad5087d48119014e90e6072f`

Google has begun to require that the makers of apps from outside its store register too, first in Brazil, Indonesia, Singapore and Thailand. Straznik is not registered, so phones there may make the installation harder.

## How cutting off works

Android lets one app at a time set up a VPN connection, and lets it choose which apps go through it. Straznik sets up a connection that leads nowhere and sends only the apps you cut off into it. Nobody reads what arrives there. All other apps connect as before. The signs of a VPN (a small key) appear only while somebody is cut off.

## What it cannot do

- Freeze another app, take away its permissions, or cover the camera. Android does not allow that to any app. Straznik opens the right page of Android settings instead.
- Tell you who uses the camera or microphone. Android says only that they are used. With usage access Straznik can say which app was on the screen, and that is a guess.
- Work together with another VPN. Android allows one at a time. When another one starts, the apps that were cut off have internet again, and Straznik says so.
- See what an app sends. An app that came with the phone may also pass data on for another one.
- Cut off an app before its very first second. Straznik hears about a new app right after it was installed.
- Cut apps off while the phone is starting. Android wakes Straznik up only after the start, so for a moment the apps that were cut off have internet.
- See apps in a work profile or of another user of the phone.
- Work when the phone stops it to save power. Some makers do that; see **Phone > Do not put me to sleep**.

The verdicts are guesses made from signs: [Rules.java](src/io/github/grypa_jj/straznik/Rules.java) has all of them with their points. "Nothing suspicious" does not mean that an app is safe.

## Build and test

You need the Android SDK (platform 35, build tools 35), a JDK and Python. There are no libraries and no Gradle, and the build downloads nothing. With JDK 17, `python android/build.py --compare Straznik.apk` tells whether a downloaded file holds the same as your own build.

```
python android/build.py --tests
python android/test.py --serial emulator-5554
```

The first command also checks the rules, the texts in both languages and that there is no INTERNET permission. The second one works only on an emulator: it taps the buttons like a person and installs [a harmless app that looks like a trojan](decoy). GitHub runs both on Android 8, 11, 14 and 15 after every change. The camera is not tested on Android 8, because the camera of that emulator breaks by itself.
