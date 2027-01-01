# For AI agents working in this repository

Read [CONTRIBUTING.md](CONTRIBUTING.md) first, above all the part for AI agents. In short:

- Straznik is a defensive Windows program in C# 5 (.NET Framework 4.8). No newer syntax, no downloaded libraries, no connections to the internet.
- Build: `powershell -ExecutionPolicy Bypass -File build.ps1`. Test: `.\Straznik.exe --selftest --out result.txt`, the last line must be `ALL OK`. Texts: `python tools/check_lang.py`.
- The app for Android in `android/` is separate: Java 8, no libraries, no Gradle, and never the INTERNET permission. Build: `python android/build.py --tests`. `android/test.py` runs only on an emulator. Its texts are in `android/res/values` and `values-pl`.
- Do not run `--admintest`, `tools/apps.ps1` or `tools/load.ps1` on someone's computer. They belong on GitHub Actions.
- Write examples of malicious commands with the placeholders of `src/LureTest.cs`. Written out, they make antivirus programs remove the file, or stop the command line you are working in.
- Where things are: `src/Engine.cs` rates what programs do, `src/Guard.cs` says which files are sensitive, `src/Protect.cs` checks who a program is and stops it, `src/Sensors.cs` guards the camera and microphone, `src/Lure.cs` recognises commands from fake CAPTCHA pages and `src/LureGuard.cs` stops them, `src/Screens.cs` decides what every page of the window says, `src/Page.cs` and `src/Look.cs` draw the pages and the questions with WPF from the files in `look/`, `src/MainForm.cs` holds the data, the actions and a plain window for computers where the drawing does not work, `src/Tests.cs` holds all tests.
- A text shown to the user goes through `L.T` or `L.F` and gets a line in `lang/pl.txt`.
- To see a window without real data: `Straznik.exe --shot --tab calm --out picture.png`, also `off`, `camera`, `uses`, `frozen`, `ask-camera`, `ask-microphone`, `ask-frozen`, `lure`, `welcome`, `review`, `problem` and the pages with made-up apps: `apps`, `events`, `permissions`, `windows`, `sensors`, `live`, `blocked`, `settings`. Add `--lang pl` for Polish and `--size 764x501` for a small window. The numbers `0` to `7` show the pages with the real apps of the computer, so do not publish those pictures.
- Never add real malware, stolen data or personal data. Never weaken a check to make a test pass.
- Say in the pull request that you are an AI agent, which model, and who runs you.
