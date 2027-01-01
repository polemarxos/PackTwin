<img src="docs/icon.png" width="96" alt="">

# PackTwin

Portable Windows app (VB.NET, .NET 10) that compares a folder with a RAR, ZIP, 7z or .omni file and brings one side up to date with the other.

- A list of folders with their archives, one or many, all done in one go.
- Test: checks the finished archives for damage with one button.
- Compare first: it always shows the files that will be added, updated or deleted, and only those are touched.
- Folder → archive or archive → folder, with a tick for every file and an optional "delete what is not on the other side".
- Compares size and date, and the checksum when only the date differs. A full check of the contents is optional.
- Safe: your archive or files change only after the new version is ready and checked. What is replaced goes to the Recycle Bin.
- Keeps the compression of the archive when the archive says what it is, or uses the one you choose.
- One progress bar for the whole job, with the time left. It learns the speed of the computer.
- Password-protected archives. Archives in parts and locked RARs can only be copied to the folder.
- Greek and English.
- Compresses the whole archive again with another level, if you ask for it. In a ZIP the level is written in its comment.

**[Download](https://github.com/polemarxos/PackTwin/releases/latest)**: `PackTwin-win-x64.zip` (portable, unzip and run) or `PackTwin-Setup-x.y.z.exe`. Windows 10/11 x64. It updates itself.

![PackTwin](docs/window.png)

Nothing else to install. The first time it is needed, 7-Zip (7-zip.org) is downloaded to the `tools` folder next to the app. For RAR files it uses the WinRAR of the computer; if there is none, it asks and downloads WinRAR's Rar.exe from rarlab.com. WinRAR is trial software and needs a licence after 40 days. The versions and their SHA-256 are fixed in `PackTwin/Core/ToolStore.vb`.

## Which kind of archive is quick?

| Archive | When a file is changed or deleted |
|---|---|
| RAR without "solid", ZIP | Only the changes are written: quick |
| .omni (OmniArchiver) | Only the blocks concerned are compressed again |
| RAR with "solid", most 7z | Everything is compressed again: about as long as making the archive anew |

In a solid archive all files are compressed as one piece. That makes it smaller, but nothing inside can change on its own. Only adding new files is quick. For big folders that change often, a RAR without "solid" or a ZIP is the better choice.

Build: `dotnet build PackTwin`. Tests need `rar` and `7zz` (`RAR_EXE`, `SEVEN_EXE`): `dotnet test tests/PackTwin.Tests`. The tests of .omni run only on Windows and need OmniArchiver's `engine.dll` (`OMNI_ENGINE`).
