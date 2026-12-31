# Measurements

How often Straznik is wrong and what it costs. Measured on GitHub Actions (Windows Server, 2 to 4 processor cores) with made-up files: 150 notes, 60 tables, 80 photos and an SSH key. Each app is installed, started or given a job, and closed after about 20 seconds. Straznik runs in a mode that only writes down what it would do. You can repeat it: [tools/apps.ps1](tools/apps.ps1), [tools/load.ps1](tools/load.ps1).

**What this does not show:** nobody was signed in to these apps, and 20 seconds is not a week of work. Your own files, accounts and habits may bring out alarms that are not listed here.

## False alarms

Measured on December 31, 2026. After that only the speed of the reaction changed, not the rating.

| Group | Apps that ran | Would be frozen | Warnings |
|---|---|---|---|
| Browsers and messengers | 10 of 12 | 0 | 0 |
| Backup and sync | 12 of 12 | 0 | 2: rclone, restic |
| Cloud drives and backup with a window | 5 of 7 | 0 | 0 |
| Programming, SSH and passwords | 12 of 12 | 0 | 0 |
| Documents, photos, sound and video | 11 of 12 | 0 | 0 |
| AI apps, notes and games | 10 of 12 | 0 | 0 |

- **rclone and restic** carry no digital signature, read all the documents and sent them over the network. That is their job, but it is also exactly what a thief does, so the warning stays. You can add them to trusted programs.
- **An error these measurements found:** checking the signature of a big app took more than three seconds on a busy machine. Straznik then treated Discord as unsigned and would have frozen it for reading its own session. Now such a program is rated mildly until the signature is known, for at most 15 seconds.
- **Two smaller errors it found:** 7-Zip was reported for opening its own archive, and a folder was mistaken for a file with copied data. Both are fixed.
- Not every app could be installed: Brave, Slack, MEGAsync, FreeFileSync, GIMP, Windsurf and Jan are missing. A few of the others closed by themselves within the 20 seconds.

## Cost

| What the computer does | Without Straznik | With Straznik | Processor, of one core | Events lost |
|---|---|---|---|---|
| Nothing | | | 0.5% | 0 |
| Copies 4,923 files | 1.0 s | 1.1 s | 8.0% | 0 |
| Compiles 12 times | 4.1 s | 4.1 s | 1.3% | 0 |
| Searches in files | 0.9 s | 0.9 s | 2.5% | 0 |

Memory: up to 43 MB in these jobs, up to 62 MB while apps were being installed.

## Reaction

Harmless imitations of a thief and of ransomware, run on every change:

| | Result |
|---|---|
| Sent before the thief was frozen | 0 to 4 KB |
| Documents destroyed by simulated ransomware before it was stopped | 5 to 10 of 300 |

All parts of the test passed on Windows Server 2022, Windows Server 2025 and Windows 11 with an ARM processor. Simulated ransomware destroyed 8, 6 and 7 files there.

### Camera and microphone

Tested on December 31, 2026 on one computer with Windows 11 26H2, with a real webcam, two microphones and the Windows Camera app. Test programs asked for pictures and sound; only their number was counted.

| | Result |
|---|---|
| Pictures a program got before consent, after a refusal and without any answer | 0 |
| Pictures without the lock, or after consent | yes, after 2 to 3 seconds |
| Time from the report of Windows to freezing the program | 0 to 4 ms |
| Sound before the microphone program was frozen | silence only, up to 0.3 seconds of it |
| Both devices turned off completely | no camera and no microphone left for programs |
| Everything as before at the end | yes |
| Processor while the lock is on and nothing happens | 3% of one core |

- **An error this test found:** Straznik learned about the use of the devices from a record that this version of Windows no longer writes, so it never asked. Now Windows reports the use directly.
- **A second one:** turning a microphone off the way Device Manager does changed nothing, programs could go on listening. Now it is done as in the sound settings.
- **Not proven:** the microphone gave only silence even without the lock, so the test shows that it was muted and unmuted, not that sound came back.

The numbers change a little from run to run, because they depend on how busy the machine is.

### Fake CAPTCHA pages

A page that copies a harmless command made to look like a trick, opened in Edge, Chrome and Firefox on Windows Server 2025, then Windows+R, Ctrl+V and Enter:

| | Result |
|---|---|
| Commands that ran without Straznik | 3 of 3 |
| Commands that ran with Straznik | 0 of 3, twice |
| Program started with the same command in another way | paused before it wrote anything |
| Processor after such a command was copied, for at most 10 minutes | 0 to 1.6% of one core |
| Tricks, instructions of ordinary installers and other texts told apart in the test | 75 of 75 |

The same test with an imitation of a browser runs on every change on Windows Server 2022 and 2025. On Windows 11 with an ARM processor every check of the protection passed too, but the command did not run there without Straznik either, so that result proves less.

The texts are examples written for the test, not a sample of real attacks, so this does not say how many real ones are missed.
