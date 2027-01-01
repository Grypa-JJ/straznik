# Privacy

**Straznik does not transfer any information to other computers.** It has no account, no statistics and no advertising, and it does not look for updates by itself. When you press a button that opens a web page, your browser opens it, not Straznik.

## What it looks at

- Which program opens which file, how much it sends and to which address. This comes from Windows. Straznik does not see what is inside the connection.
- How scripts, browsers and AI agents were started, to tell which script or agent it is. The command line itself is not saved.
- When a program looks suspicious, Straznik reads up to 20 of the documents that program opened, to check whether they contain ID, card or account numbers, keys or passwords. It keeps the kind and the count, for example "card numbers: 2", never the numbers themselves.
- The first part of documents that were just changed, to notice encryption.
- The text you copy, to notice an address or account number that another program replaces, and a command that a web page wants you to run. For a command also the address of the page, which the browser puts on the clipboard next to the text. The text is not saved. When Straznik stops a command, the list of events keeps the name of the program and of the website.

## What it keeps on your computer

In the folder `data` next to the program:

| What | How long |
|---|---|
| What each app did: kinds of files it read, addresses, amounts. For browsers the addresses are left out. | 90 days |
| Warnings and reports, with names of files and programs, and of websites that wanted you to run a command | until you delete them |
| Your decisions, hours of protection and settings of the window | until you uninstall |
| Lists of your apps, programs that start with Windows, things taken away from a program | until you uninstall |

Trusted and blocked programs are kept in the Windows registry under `HKLM\SOFTWARE\Straznik`.

**Settings > Delete what was recorded about apps** removes the first item at once. Uninstalling removes everything the installed copy kept. If you only ran the file without installing it, delete its `data` folder yourself.

## On Android

[Straznik for Android](android/README.md) has no permission to use the internet, so it cannot send anything. It reads the list of your apps, their permissions and a few settings of the phone. It does not see what apps send, does not take pictures and does not listen; Android only tells it that the camera or microphone is used.

It keeps on the phone the list of apps with their permissions, your decisions, and events from the last 90 days. They are left out of Android backups, and uninstalling removes them.

## When you share something

A report has a button that saves a copy without names. **Report a problem** shows the whole text before you copy it. Straznik sends neither of them.

Straznik can ask Microsoft Defender to check a file. Defender follows its own settings in Windows Security, which may include sending samples to Microsoft.
