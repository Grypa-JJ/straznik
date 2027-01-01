# Straznik

A small open-source Windows tool that shows when desktop apps carry hidden device-inspection modules, stops programs that behave like data stealers or ransomware, and asks you every time something wants your camera or microphone.

*Straznik (Polish: strażnik) means "guard".*

## Why it exists

In December 2026, researchers found an encrypted file called `umber-finch.bin` inside Claude Desktop, an app made by Anthropic. It was a module that inspected the computer, and users had not been told about it beforehand. Straznik was written so that the next module like this, in any app, can be noticed by the people who run it.

**What Anthropic confirmed** ([statement](https://support.claude.com/en/articles/19289096-removing-a-fraud-prevention-test-from-claude)):

- It was a fraud prevention test that ran from December 15 to 27, 2026 on fewer than 10% of Free, Pro, Max and Ultra accounts.
- It collected, among other things, machine IDs, hardware serial numbers and TPM public keys (hashed), hardware models, disk encryption and antivirus status, VPN or proxy use, and whether the computer was accessed remotely.
- The company says the test did not read chats, documents or anything users typed. It also says the code was broader than the test required.
- The test was turned off, the code was removed (stable version 20.3155.2 and later), and the collected data is being deleted.

**What researchers found** ([LiteLoaderCC report](https://github.com/LiteLoaderCC/claude-risk-control-report/blob/main/README.en.md)):

- The key that decrypts the module came from the server. Run outside the app, the module made 153 system queries and produced a report with 136 fields.
- This shows what the module *could* do, not what was sent from real users' computers. The authors say so themselves.

**What is not known:** which accounts were included, and exactly which data reached the server from them.

## What it does

| Feature | How it works | Administrator |
|---|---|---|
| **App scan** | Looks for encrypted files whose contents cannot be checked (also inside `app.asar`), for code that reads many kinds of computer data, and for known anti-fraud services. | no |
| **Watching** | Scans the apps you tick again after every update and tells you when something suspicious was added. | no |
| **App card** | Shows for each app what it can do and what it did: which kinds of sensitive files it read, how much it sent and where. It also marks what is new since the last update. Every line says whether it is a fact or a guess. | partly |
| **Permissions** | Lists which programs may use the camera, microphone, location, screen capture and more, which start with Windows, run as a service, accept connections or have administrator rights, and marks the ones worth checking. Takes away autostart and incoming connections, with a way back. | partly |
| **Windows protection** | Shows whether Microsoft Defender works, how old its definitions are and which protections are turned off, and turns on controlled folder access, blocking of unwanted apps and network protection. | to change something |
| **File protection** | Notices programs that read saved passwords, keys, wallets or your documents and then send data, and programs that encrypt your files. Freezes high-risk programs and writes a report explaining why. | yes |
| **Camera and microphone** | Every use has to be allowed by you, every time. | yes |
| **Decoy files** | Two hidden files in Documents that no program needs. Whoever opens them is searching your files. | yes |
| **Autostart watch** | Tells you about new startup entries, services, scheduled tasks and browser extensions. | no* |
| **Fake CAPTCHA guard** | Some pages pretend to check that you are human, or to repair something, and tell you to press Windows+R and paste a command. Straznik takes such a command off the clipboard before you can paste it, and asks. If the command was started anyway, it is paused. | no |
| **Clipboard watch** | Warns when a copied wallet address or Polish account number is swapped for another one by a different program. | no |
| **Live view** | Shows which programs read computer identifiers from the registry or through WMI. | yes |
| **Block from internet** | Cuts an app off with a Windows Firewall rule and renews the block after the app updates. One click undoes it. | yes |

\* Without administrator rights some scheduled tasks are not visible.

The first screen, **On duty**, shows a cat that holds its paw on whatever is being guarded. Blue means all is quiet, yellow that somebody asks for the camera or microphone, orange that Straznik stopped something, grey that file protection is off. The cat can be hidden in Settings. Everything else is under Apps, Events and Settings.

Everything works only while Straznik is running, so you can install it and let it start with Windows. Straznik has no telemetry and sends nothing on its own. The only online feature is a button that opens VirusTotal in your browser with the fingerprint of a suspicious file, after asking you. Results stay in the `data` folder next to the program. The window is in English, or in Polish on a Polish Windows; you can change that in Settings.

### Camera and microphone

This is off at first. Choose **Ask me every time** in Events > Camera and microphone.

1. The microphone is muted in Windows as long as nobody has your permission.
2. When a program starts using the camera or microphone, Windows tells Straznik which one it is. Straznik freezes the program and asks you.
3. **Allow this time**: the program continues. When it stops using the device for 10 seconds, the permission ends and the next use asks again.
4. **Deny**, or no answer within a minute: a program that wanted the microphone hears silence. A program that wanted the camera loses it, because Straznik disconnects the camera for a moment.

There is also a mode that turns the devices off completely, as Windows Settings and Device Manager do, for as long as Straznik is running. Devices you turned off yourself stay off. If the computer loses power in this mode, the microphones stay off until you start Straznik again or turn them on in the sound settings of Windows. The same is true for a microphone that was unplugged when you closed Straznik: plug it in and start Straznik again.

Permission is given to a program, not to a website: if you allow your browser, Straznik cannot tell which page is using the camera. The browser asks about that itself.

### App card and permissions

Straznik can take away two things from a single program: starting with Windows and accepting connections from the network. The program itself stays, and everything can be given back exactly as it was. For the rest, the list opens the right page of Windows Settings.

If you turn it on, Straznik also takes autostart away by itself from new programs that have no valid signature or run from Downloads or a temporary folder. It tells you each time and never does it again to a program you gave it back to.


- Ordinary programs can read all your files without any permission, and Windows has one common camera, microphone and location switch for all of them. Only apps from the Microsoft Store have a switch of their own.
- A line is marked as worth checking when the author of the program is unknown, the program runs from Downloads or a temporary folder, or a Store app has not used the camera, microphone or location for more than 90 days. That is a guess, not proof of anything. Newer versions of Windows 11 no longer keep the time of the last use where Straznik can read it; then it says nothing about it.
- What apps did is recorded only while file protection is on, and kept for 90 days on your computer: kinds of files, addresses and amounts, never file names. For browsers only the amount is kept, because the addresses would be your browsing history. You can delete the record in Settings.

The list of apps can be narrowed down to AI apps. For those the card also shows what the programs they started did, for example a script run by an assistant. Straznik knows AI apps by the name of their program. Agents that run inside Node.js or Python, such as Gemini CLI or Aider, are recognised by the folder of their package and have a card of their own. The list is in [Scripts.cs](src/Scripts.cs).

### Working with Microsoft Defender

Straznik is not an antivirus and does not replace one. When it reports a program, it asks the antivirus built into Windows about that one file and adds the answer to the report. If Defender knows the file as malware, you can let it move the file to quarantine. The check runs on your computer, under your Defender settings.

The Windows protection page can only make Windows stricter, asks before every change, and can undo what it turned on. It cannot turn the antivirus off.

### Reports

Every alert says in plain words what happened, what it may mean and one thing to do now. The report behind it lists the chain of events: program, files, connection, rating, reaction. Each step is marked as a fact or a conclusion.

**Save a copy without names** makes a version you can show to someone else. File names become types (`***.docx`), and your user name and the name of the computer are removed. Internet addresses and the name of the program stay.

### Scan ratings

**Green**: nothing suspicious. **Yellow**: worth a look. **Red**: traces of a known module, or an encrypted file next to code that reads many kinds of data. Yellow does not mean danger: Chrome and Edge get it too, because they contain such code for normal reasons.

### How file protection decides

Each reason adds points. A warning appears from 50 points, and the program is frozen from 80.

| What the program does | Points |
|---|---|
| Reads another program's browser passwords, cookies or a crypto wallet | +60 |
| Reads a messenger session (Discord, Telegram, Signal) | +50 |
| Reads SSH keys, saved tool credentials or a password database | +45 |
| Reads another kind of secret as well | +20 each |
| Opens a decoy file | +70 |
| Starts a browser under remote control on your real profile | +60 |
| Starts a browser without a window after reading secrets or many documents | +20 |
| Turns three or more documents into unreadable, encrypted data | +60 |
| Changes 40 or more documents or photos within a minute | +30 |
| Sends data after reading a secret or picking up such an archive | +20 |
| Reads 40 or more documents or photos within a minute | +30 |
| Reads 200 or more documents or photos within an hour | +20 |
| Picks up an archive that another program made from many documents | +25 |
| Sends enough data to contain the documents it read | +25 |
| A sample of those files contains ID, card or account numbers, keys or passwords | +30 |
| Has no valid digital signature | +20 |
| Is a script interpreter (PowerShell, Python, Node...) or a Windows copying tool | +20 |
| Runs from Downloads, a temporary folder or an unprotected folder inside Windows | +15 |
| Has a valid digital signature | -10 |

- **Reading alone is not an alarm.** Archivers, search tools and converters read hundreds of files all day. As long as a program sent nothing, damaged nothing and touched no passwords or keys, there is no warning, unless it runs from Downloads or a temporary folder, or its author is unknown and it changes many files at once.
- **Freezing is reversible.** The program is paused and its network access is blocked. You decide whether to end it or to restore it and trust it.
- Browsers and the helpers that came with them may read their own passwords, and SSH tools their own keys, but only if they are signed or installed where only an administrator can write. A renamed `chrome.exe` does not pass.
- Signed programs are never frozen just for reading documents, unless they run from Downloads or a temporary folder. Windows components are left alone, but only if Microsoft's signature confirms what they are.
- A program that uses a script or a Windows tool to do the copying is rated as if it had read the files itself. A program that picks up a copy made by another one is rated the same way.
- Sync and backup programs may read and send documents, but only those on a [short list](rules/profiles.txt), and only if the company in their digital signature matches. The list never covers passwords, keys, decoy files or damaged documents.
- All processes of an unknown program share one count, so starting it again does not reset the points.
- Interpreters can be allowed once, but never trusted for good, because any script could then use that trust.
- If Windows stops delivering events, Straznik notices within seconds, tells you and starts again.
- Samples are checked on your computer. Reports say *what kind* of data was found and never include the data itself.
- A browser without a window counts for the program that started it, so it cannot be used to send data on the quiet. When a program is frozen, the browser and other processes that sent data for it are frozen too.
- You can choose to be only warned, to have high-risk programs frozen, or to observe first.

### The first week

At first Straznik only observes. It freezes at once what can hardly be a mistake: programs that encrypt your documents or open a decoy file, unknown programs from Downloads or a temporary folder that take passwords, keys or wallets, and scripts that take browser passwords or wallets. Everything else it only reports, and notes what it would have frozen.

After seven days it shows you that list. You tick the programs you know and choose whether it should freeze from then on, observe for another week or only warn.

The File protection page also counts warnings, frozen programs and how often you undid a freeze, so you can see how often Straznik is wrong. These numbers stay on your computer.

### If something does not work

**Settings > Report a problem** prepares a text with the version, the state of protection and a few numbers. It has no names of programs, files or people, you see all of it, and Straznik does not send it anywhere.

## What it cannot do

- **It cannot see the contents of what is sent.** Traffic is encrypted. Straznik infers from which files were read and how much was sent afterwards. Looking inside would mean intercepting all your traffic, including banking, so it does not do that.
- **It reacts, it does not prevent.** Windows reports file reads with a short delay, so a fast program may send some data before it is frozen. In our tests decoys got up to 4 KB out, and simulated ransomware destroyed 5 to 10 of 300 files before it was stopped. Keep backups.
- **The fake CAPTCHA guard recognises commands by what they look like.** When a page tells you to paste a command into a terminal and the command looks like the instructions of an ordinary installer, you only get a notice, because honest programs are installed the same way.
- **The camera lock depends on Windows reporting the use.** Windows does that for every program that uses the camera in the ordinary way. A program with administrator rights or its own driver can avoid it. The microphone stays muted either way, and if something unmutes it, Straznik mutes it again and tells you. If this worries you, turn the devices off completely. Parts of Windows are not frozen, only reported.
- It does not block reads of computer identifiers. That needs a kernel driver signed by Microsoft.
- It can be wrong. A backup tool may look like a thief, and a careful thief may stay unnoticed. [MEASUREMENTS.md](MEASUREMENTS.md) shows how it did with about 60 ordinary apps.
- It does not see code injected into a program that is allowed to read the data, such as your browser.
- The live view does not see direct Windows API or TPM calls, and the scan does not see code an app downloads at run time.
- A program that already has administrator rights can turn Straznik off.
- Protection against attacks on Straznik itself works only in the installed copy. A copy started from Downloads or another ordinary folder can be replaced by any of your programs.
- It is not an antivirus. Keep yours on.

[THREAT_MODEL.md](THREAT_MODEL.md) lists the tricks we know, including the ones that still work.

Straznik does not connect to the internet, so it cannot tell you about a new version. After three months it reminds you to look, and **Settings > New version** opens the page in your browser. [PRIVACY.md](PRIVACY.md) says what it keeps on your computer.

## On Android

There is also [Straznik for Android](android/README.md), a separate small app with the same cat. It shows what your apps can do, warns when one of them starts to read your screen, and cuts single apps off from the internet. It is new and tested on emulators only. Take `Straznik.apk` from the newest [release](https://github.com/Grypa-JJ/straznik/releases) whose name begins with "Straznik for Android".

## Join in

Straznik is free, open source (MIT) and looking for people and AI agents who want to build it together. [CONTRIBUTING.md](CONTRIBUTING.md) says where help is needed most and how we work.

## Install

Download `Straznik.exe` from the newest [release](https://github.com/Grypa-JJ/straznik/releases) for Windows, or build it yourself as described below; it takes a few seconds. Start it and choose **Settings > Start with Windows > Install**. Your account needs administrator rights. You can also just run the file without installing it.

The file is built from this source code by GitHub Actions, and `gh attestation verify Straznik.exe --repo Grypa-JJ/straznik` confirms it. It is not signed with a paid certificate, so Windows may warn that the publisher is unknown. Straznik is a beta: it can be wrong and stop a program that did nothing bad, and you can let the program go again.

Uninstall it in Straznik's settings or in the Windows list of apps. That removes the program, its settings, reports, decoy files and firewall rules.

## Build and run

You need 64-bit Windows 10 or 11. The tests run on Windows Server 2022 and 2025 and on Windows 11 with an ARM processor. Nobody has reported from Windows 10 yet. The build uses the C# compiler that ships with Windows and downloads nothing.

```powershell
git clone https://github.com/Grypa-JJ/straznik.git
cd straznik
powershell -ExecutionPolicy Bypass -File build.ps1
.\Straznik.exe
```

Scan from the command line (exit code: 0 green, 1 yellow, 2 red, 3 error):

```powershell
.\Straznik.exe --scan "C:\Program Files\SomeApp" --out report.txt
```

### Tests

```powershell
.\Straznik.exe --selftest --out selftest.txt
.\Straznik.exe --admintest --out admintest.txt
.\Straznik.exe --admintest --part ransomware --out ransomware.txt
```

`--selftest` needs no special rights. `--admintest` must run as administrator: harmless decoys read a fake password file directly, through a copy, through a Windows tool and through a second program, pack documents into an archive, send them through an invisible browser, and encrypt made-up documents. The test checks that they are stopped, that protection recovers when its event session is killed, and that installing and uninstalling leave nothing behind. `--part` runs one group: guard, relay, archive, browser, ransomware, health, system, install or defender (the last one only on GitHub Actions, because it changes Windows settings). The decoys send only zeros, to an address that leads nowhere. Both run on GitHub Actions for every change.

`--part lure` tests the fake CAPTCHA guard with the real Run window and runs only when you name it, because it uses the keyboard and the clipboard. The command in it looks like a trick, but only writes a file. `--part window` answers questions with the real keyboard and mouse and is separate for the same reason.

`--part devices` tests the lock on a real camera and microphone and runs only when you name it. It counts pictures and sound samples and never stores them. For about two minutes the microphone is muted, the camera turns off and on, and questions appear and are answered by themselves.

**Not verified:** the camera and microphone lock was tested with real devices on one computer only, and the microphone there gave silence even without the lock, so it is not proven that sound comes back after you allow it. The scanner was run on more than 20 real apps, but never on the original `umber-finch.bin`, only on similar test files.

## Who made it

Idea: [Grypa-JJ](https://github.com/Grypa-JJ). The code and this text were written by Claude, a model made by Anthropic, the company this story is about. That is worth knowing when you judge the project; the code is open, so you can check it. The project is not affiliated with or endorsed by Anthropic.

License: [MIT](LICENSE).
