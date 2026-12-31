# Changelog

## 1.1.0

- New: a list of archives. Add as many folders with their archives as you like, compare them all and synchronize them all in one go. Each line has its own direction, and one that fails doesn't stop the rest.
- Faster with big archives: the copy at the start is gone on normal Windows (NTFS) drives, and less free space is needed. Your archive still stays untouched until the new one is ready and tested. USB sticks with FAT or exFAT and some network drives still need the copy.
- After "Stop", no temporary file of WinRAR is left behind.

## 1.0.0

- First version: compares a folder with a RAR, ZIP or 7z file and brings one side up to date with the other, in either direction.
- Makes the archive if it does not exist yet.
- Works on a copy, tests it, and only then replaces the old one, which goes to the Recycle Bin.
- Portable: 7-Zip, and WinRAR's Rar.exe if you have no WinRAR, are downloaded to the `tools` folder when they are needed.
- Keeps the compression level of the archive, or uses the one you choose. In a ZIP the level is written in its comment.
- "Compress everything again" packs the whole archive from the start with another level.
- One progress bar for the whole job, with the time left.
- Password-protected archives, Greek and English, updates itself.
