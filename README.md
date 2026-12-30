# Straznik

A small open-source Windows tool that shows when desktop apps carry hidden device-inspection modules, and stops programs that behave like data stealers.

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
| **File protection** | Notices programs that read saved passwords, keys, wallets or your documents and then send data. Freezes high-risk programs and writes a report explaining why. | yes |
| **Live view** | Shows which programs read computer identifiers from the registry or through WMI. | yes |
| **Block from internet** | Cuts an app off with a Windows Firewall rule. One click undoes it. | yes |

Watching and protection work only while Straznik is running. Straznik sends nothing anywhere and has no telemetry. Results stay in the `data` folder next to the program.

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
| Sends data after reading a secret | +20 |
| Reads 40 or more documents or photos within a minute | +30 |
| Sends enough data to contain the documents it read | +25 |
| A sample of those files contains ID, card or account numbers, keys or passwords | +30 |
| Has no valid digital signature | +20 |
| Is a script interpreter (PowerShell, Python, Node...) | +20 |
| Runs from Downloads or a temporary folder | +15 |
| Has a valid digital signature | -10 |

- **Freezing is reversible.** The program is paused and its network access is blocked. You decide whether to end it or to restore it and trust it.
- Browsers may read their own passwords, and SSH tools their own keys, but only if they are signed or installed where only an administrator can write. A renamed `chrome.exe` does not pass.
- Signed programs are never frozen for documents alone, unless they run from Downloads or a temporary folder. Windows components are never frozen.
- Samples are checked on your computer. Reports say *what kind* of data was found and never include the data itself.
- Automatic freezing can be turned off, which leaves warnings and reports.

## What it cannot do

- **It cannot see the contents of what is sent.** Traffic is encrypted. Straznik infers from which files were read and how much was sent afterwards. Looking inside would mean intercepting all your traffic, including banking, so it does not do that.
- **It reacts, it does not prevent.** Windows reports file reads with a short delay, so a fast program may send some data before it is frozen.
- It does not block reads of computer identifiers. That needs a kernel driver signed by Microsoft.
- It can be wrong. A backup tool may look like a thief, and a careful thief may stay unnoticed. For example, one that passes data to a second program is not linked to it.
- The live view does not see direct Windows API or TPM calls, and the scan does not see code an app downloads at run time.
- A program that already has administrator rights can turn Straznik off.
- It is not an antivirus. Keep yours on.

## Build and run

You need 64-bit Windows 10 or 11. The build uses the C# compiler that ships with Windows and downloads nothing.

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
```

`--selftest` needs no special rights and changes nothing. `--admintest` must run as administrator: it starts a harmless decoy that reads a fake password file and sends zeros to an address that leads nowhere, checks that the decoy is frozen and blocked, and removes everything it created. Both run on GitHub Actions for every change.

The scanner was also run on more than 20 real apps. It has not been run against the original `umber-finch.bin`, only against similar test files.

## Who made it

Idea: [Grypa-JJ](https://github.com/Grypa-JJ). The code and this text were written by Claude, a model made by Anthropic, the company this story is about. That is worth knowing when you judge the project; the code is open, so you can check it. The project is not affiliated with or endorsed by Anthropic.

License: [MIT](LICENSE).
