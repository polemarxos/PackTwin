# Changelog

## 1.0.0

- First version: compares a folder with a RAR, ZIP or 7z file and brings one side up to date with the other, in either direction.
- Makes the archive if it does not exist yet.
- Works on a copy, tests it, and only then replaces the old one, which goes to the Recycle Bin.
- Portable: 7-Zip, and WinRAR's Rar.exe if you have no WinRAR, are downloaded to the `tools` folder when they are needed.
- Keeps the compression level of the archive, or uses the one you choose. In a ZIP the level is written in its comment.
- "Compress everything again" packs the whole archive from the start with another level.
- One progress bar for the whole job, with the time left.
- Password-protected archives, Greek and English, updates itself.
