# Changelog

## 1.3.2

- **.omni: OmniArchiver's engine 0.8.0.** It uses all the cores of the processor, so it is faster on computers with many cores. The archives can come out up to about 3 % larger.
- It remembers how fast this computer was with .omni, so the time left is closer from the second time on.
- It writes a newer .omni format. Older archives open as before, but one that is made or changed now needs **OmniArchiver 1.5.0 or newer**. PackTwin tells you before it changes an older one.
- The new engine (1.4 MB) is downloaded by itself the next time you use an .omni.

## 1.3.1

- The time is worked out anew, before and during the work. It now depends on your processor, on how many files there are and on what they are: photos, videos and other packed files take another time than documents.
- It learns from every job on your computer. Until it has done a job of that kind, it says that the time is a rough guess.
- With several lines, the time of the lines still to come is corrected after each one, and the percent follows the time.
- While a percent takes long, the time left no longer runs down to nothing.
- For .omni the time left comes from OmniArchiver's engine itself.
- Putting thousands of small files from a RAR into a folder starts much quicker.

## 1.3.0

- **OmniArchiver's .omni files:** compare, synchronize both ways, test and compress again, like RAR, ZIP and 7z. Password, recovery record, comment and level stay as they are.
- OmniArchiver does not have to be installed. Its engine (1.3 MB) is downloaded to the `tools` folder the first time it is needed.
- Files are added, replaced and deleted in one pass, and the engine checks every block while it writes it.
- The .omni format is experimental and may still change: keep the original files too. The levels above Fast also take long to unpack, so a new .omni is made with Fast unless you choose another level.
- An .omni holds no readable checksums. So a file whose date alone is different counts as changed, unless "Compare the contents too" is on in Settings.

## 1.2.1

- Much faster for "solid" archives (most 7z files, and RAR files made with the solid option). They were compressed again twice, once for the files that go in and once for those that go out. Now it happens once.
- After synchronizing, only what was compressed now is tested, not the parts that were carried over unchanged. The button "Test" or a new setting still tests everything.
- With "Compare the contents too", files are no longer read a second time just before synchronizing.
- The time shown beforehand now takes solid archives into account, and you are told before synchronizing when an archive is solid.

**About solid archives:** in a solid archive all files are compressed as one piece. It is smaller, but when one file is changed or deleted, everything has to be compressed again, so synchronizing takes about as long as making the archive anew. Only adding new files is quick. For big folders that change often, use a RAR without the solid option or a ZIP: there only the changes are written.

## 1.2.0

- One window with one list: every folder and its archive is a line of the list, also when there is only one.
- Compare always comes first. Below the list you see every file that will be added, updated or deleted, for one line or for several together, and can untick what you don't want. "Synchronize" stays off until every ticked line has been compared.
- Only changes that were shown are made. If something else changes in the meantime, it is left alone and you are told to compare again.
- New button "Test": reads every file inside the ticked archives and tells you if one is damaged. It changes nothing.
- New lines are compared as soon as you add or change them.
- Compression and the place inside the archive are now chosen for each line with "Edit…". "Compare the contents too" is in Settings.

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
