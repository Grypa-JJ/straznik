**The first version with a ready file. It is a beta:** it can be wrong, and it can stop a program that did nothing bad. A stopped program loses nothing and you can let it go again.

Straznik shows what the programs on your Windows computer do with your data, stops the ones that behave like data stealers or ransomware, and asks you when something wants your camera or microphone. It works next to your antivirus, not instead of it. There is no account, and it sends nothing on its own.

## How to start

1. Download `Straznik.exe` below. You need 64-bit Windows 10 or 11.
2. Windows may warn that the publisher is unknown, because the file is not signed with a paid certificate. If you want to be sure that it was built from this source code, check it first: `gh attestation verify Straznik.exe --repo Grypa-JJ/straznik`
3. Start it. **Settings > Start with Windows > Install** keeps it running all the time. File protection and the camera guard need administrator rights.

## What it does

- **Looks after your files.** It notices programs that read saved passwords, keys, wallets or documents and then send data, and programs that encrypt your files. For the first seven days it stops only what can hardly be a mistake, then shows what else it would have stopped and lets you decide.
- **Asks about the camera and microphone** every time, if you turn it on, or keeps both completely off.
- **Stops fake CAPTCHA pages.** When a page copies a command and tells you to paste it with Windows+R, Straznik takes it off the clipboard and asks.
- **Has a card for every app:** what it may do, which kinds of sensitive files it read, where it sent data and what changed after an update. AI apps have their own view.
- **Shows all permissions in one list,** with the doubtful ones marked, and can take away starting with Windows and accepting connections.
- **Works with Microsoft Defender:** checks a suspicious program and shows which protections of Windows are turned off.
- **Explains itself in plain words,** in English and Polish, with facts and guesses kept apart. And there is a cat.

## What you should know

- It reacts, it does not prevent: a fast program may send a little before it is stopped. [THREAT_MODEL.md](https://github.com/Grypa-JJ/straznik/blob/v0.4.0/THREAT_MODEL.md) lists the tricks that still work, and [MEASUREMENTS.md](https://github.com/Grypa-JJ/straznik/blob/v0.4.0/MEASUREMENTS.md) says how often it was wrong with about 60 ordinary apps.
- The camera and microphone guard was tested with real devices on one computer only, and nobody has reported from Windows 10 yet. Please [tell us](https://github.com/Grypa-JJ/straznik/issues) how it works on yours.
- If the computer loses power while the devices are completely off, the microphones stay off until you start Straznik again or turn them on in the sound settings of Windows.
