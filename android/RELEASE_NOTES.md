**The first version for Android. It is a beta, tested on emulators only** (Android 8, 11, 14 and 15). Nobody has used it on a real phone for longer yet.

Straznik shows what your apps can do, warns you about the tricks that banking trojans use, and cuts single apps off from the internet. It works next to Google Play Protect, not instead of it. **It has no permission to use the internet itself, so it cannot send anything.**

## How to start

1. Download `Straznik.apk` below to your phone. You need Android 8 or newer.
2. Open it and allow the installation from this source. Android may warn you, because the app is not from a store.
3. Tap **Start guarding**, then **Let me cut apps off** and agree to the VPN. That VPN leads nowhere: only the apps you cut off go into it.

To check first that the file was made from this source code: `gh attestation verify Straznik.apk --repo Grypa-JJ/straznik`

## What it does

- **Holds new apps from outside a store:** no internet until you agree.
- **Warns when an app can read your screen.** If the app is not from a store, Straznik first cuts it off and then asks you.
- **Cuts any app that you installed off from the internet** when you ask it to.
- **Has a card for every app:** where it came from, what it can do and why it looks doubtful.
- **Writes down when the camera and microphone were used,** and warns when the camera works with the screen off.
- **Checks the phone:** security updates, screen lock, debugging.
- English and Polish, light and dark. And there is a cat.

## What you should know

- Android does not let any app freeze another one, take away its permissions or cover the camera. Straznik opens the right page of Android settings instead.
- Android allows one VPN at a time. Next to another VPN, cutting off does not work.
- After the phone starts, the apps you cut off have internet until Android wakes Straznik up. On emulators that took up to half a minute.
- Some phones stop apps to save power. Use **Phone > Do not put me to sleep**.
- Not checked yet: real phones, battery use, the microphone.

[More about it](https://github.com/Grypa-JJ/straznik/blob/main/android/README.md). Please [tell us](https://github.com/Grypa-JJ/straznik/issues) how it works on your phone.
