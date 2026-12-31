# Threat model

What Straznik defends against, what it does not, and how someone could attack Straznik itself. "Tested" means that an automated test does it on every change.

## Who we defend against

| Attacker | What Straznik does |
|---|---|
| A data stealer running with your normal rights | Notices the read of passwords, keys, wallets or many documents, and freezes the program before most of the data leaves. Tested. |
| Ransomware running with your normal rights | Stops it after the first damaged files. Tested. |
| An ordinary app that collects more than it says | Shows hidden modules, reads of computer identifiers and changes after updates. |
| A program that wants to listen or watch | Asks you about every use of the camera and microphone. Tested on every change with simulated devices, and by hand with a real camera and microphone. |

## Who we do not defend against

- **A program with administrator rights or its own driver.** It can turn Straznik off.
- **Code injected into a program that is allowed to read the data**, such as your browser.
- **Someone who has physical access** to an unlocked computer.
- **The makers of Windows, or of Straznik.** You have to trust both.

## Ways around the protection

| Trick | Status |
|---|---|
| Let a script or a Windows tool read the files | Counted for the program that started it. Tested. |
| Copy the data, let another program send the copy | The copy is followed for an hour. Tested. |
| Pack documents into an archive first | The archive is followed for an hour. Tested. |
| Read slowly, below 40 documents a minute | 200 documents within an hour count as well. Tested. |
| Send through a browser nobody can see | Counted for the program that started the browser, and the browser is frozen too. Tested. |
| Create thousands of files to push out the traces | Each program has its own limit. Tested. Hundreds of thousands of files within an hour could still do it. |
| Hold a file open so that checking it never ends | Every check has a time limit. Tested. |
| Make the program file huge, so that checking its signature takes long | Until the signature is known the rating is milder, for at most 15 seconds. Encrypting documents is stopped at once anyway. Files that carry no signature get no such time. Tested. |
| Restart the program after every few dozen documents | All processes of an unknown program share one count, and so do all runs of one script. Tested. **Open** for signed programs and for a script that changes its name every time. |
| Live in a folder whose path is longer than 260 characters, where many programs cannot look | Seen, rated and frozen like any other program. Tested. |
| Take the name of a program that may send documents, such as `OneDrive.exe` | The company in the digital signature must match too ([list](rules/profiles.txt)). Tested. |
| Get you to run the command yourself: a fake CAPTCHA, update or repair page that copies a command and tells you to paste it (ClickFix, FileFix) | Taken off the clipboard when the Run window comes to the front, and you are asked. For a folder window, the file window of a browser and a terminal the same happens if the command also hides something. Tested with the real Run window and with Edge, Chrome and Firefox. |
| Get the same command past the clipboard, for example from the clipboard history | A program started with a command that was on the clipboard in the last 10 minutes is paused before it does anything. Tested. |
| Let you paste a command that looks like the instructions of an honest installer into a terminal | **Open.** You only get a notice. |
| Let you type the command, or paste it in several harmless-looking pieces | **Open.** What it starts is watched like any other program. |
| Hand the data to a browser window you already have open | **Open.** It looks the same as your own upload. |
| Read fewer than 200 documents an hour | **Open.** Reports it only if a sample contains ID, card or account numbers, keys or passwords, and the program looks suspicious. |
| Use the first week, when Straznik only observes | **Partly open.** Ransomware, decoy files and unknown programs from Downloads or a temporary folder that take secrets are frozen anyway. The rest is only reported. |

## Attacks on Straznik itself

| Attack by a program without administrator rights | Defence |
|---|---|
| Replace the program file, settings or reports | The installed copy lives in Program Files, settings in HKLM. Only administrators can write there. A copy that was not installed has no such protection. |
| Change the logon task | Only administrators can change it. Tested. |
| Set variables that make .NET load a foreign DLL into the administrator's copy (`COR_PROFILER`) | The task clears them before Straznik starts. Tested, together with proof that the attack works on an ordinary task. |
| Set such variables before the installation, or leave a `.config` file next to Straznik | Straznik does not ask for administrator rights then, and says why. Tested. It cannot help when you start it with *Run as administrator* yourself. |
| Leave a DLL next to Straznik in Downloads, to have it loaded | DLLs are taken only from Windows folders. Tested. |
| Put a link among the files that the installation takes over | Links and foreign files are skipped. |
| Read your history from another account on the computer | Only you and administrators can read it in the installed copy. Tested. |
| Pretend that Straznik is already running, so that it does not start | A real running copy is required, not just its name. Tested. |
| Change the record of camera use that Windows keeps, to hide from Straznik | Straznik asks Windows directly who uses the devices. The record is only a second opinion. |
| Make a question appear just when you click or type something else | A question takes no answer for the first 0.7 seconds, also when it was hidden under another one. Tested. |
| Write a false record of camera use to get a service frozen | Services and parts of Windows are never frozen for that. |
| Damage the files of Straznik so that it crashes on start | Damaged data is skipped. Tested with hundreds of damaged files. |
| Send damaged Windows events, so that Straznik crashes | Tested with 60,000 damaged events: nothing outside the event is ever read. |
| Send false events about site names, so that the report shows a harmless one | Works, but the real address stands next to the name, and names never lower the rating. |
| Start a script with a command line made to break Straznik | A path that cannot exist is ignored. Tested. |
| Point the history at a program instead of a report | Only `.html` files are opened, with your normal rights. |
| Stop the Windows event session (needs administrator rights) | Noticed within seconds and restarted. Tested. |
| Flood Windows with events | You get a warning that events are being lost. What was lost is not checked. |

Found another way? Please open an issue. If it can be used to harm people, [report it privately](SECURITY.md) instead.
