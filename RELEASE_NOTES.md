**Beta.** New in this version:

- **A card for every app:** what it may do, which kinds of sensitive files it read, where it sent data and what changed after an update. AI apps have their own view, also agents that run inside Node.js or Python.
- **Permissions in one list,** with the doubtful ones marked. Straznik can take away starting with Windows and accepting connections, and give both back.
- **It observes first.** For seven days it freezes only what can hardly be a mistake, then shows what it would have frozen and lets you decide.
- **Fewer false alarms.** Reading or packing documents without sending them is no longer reported. [Measured](MEASUREMENTS.md) with about 60 ordinary apps.
- **A new look.** One screen says in one sentence what is going on, with a cat that holds its paw on your camera until you agree. Every page and every question looks the same way, and every page fits on one screen: a list on the left, what is known and what you can do on the right. If you prefer it plain, the cat can be hidden.
- **Works with Microsoft Defender:** checks a suspicious program, shows the state of Windows protection and turns on what is off, one setting at a time.
- **Reports in plain words,** with facts and guesses kept apart, and a copy without names that you can share.
- More tricks of thieves are closed, among them archives, slow reading, hidden browsers and restarting a program or a script. [THREAT_MODEL.md](THREAT_MODEL.md) lists them, with the ones that still work.
- **The camera and microphone lock works on new versions of Windows 11.** It used to rely on a record that these versions no longer write, so it never asked. Now Windows itself reports who uses the devices, before the first picture.
- **Stops fake CAPTCHA pages.** When a page copies a command and tells you to paste it with Windows+R, Straznik takes it off the clipboard and asks. Works without administrator rights.
- **Turning the devices off completely now works for microphones too.** Until now programs could go on listening.
- **Safer itself:** loads libraries only from Windows folders, keeps your history away from other users of the computer and survives damaged files.

**Not verified yet:** the camera and microphone lock was tested with real devices on one computer only. Please report how it works on yours.

The file is not signed with a paid certificate, so Windows may warn that the publisher is unknown. It was built from this source code by GitHub Actions; you can check that with `gh attestation verify Straznik.exe --repo Grypa-JJ/straznik`.
