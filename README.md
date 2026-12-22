# MHCommander

A lightweight two-panel file manager for Windows in the style of Total Commander:
two panels side by side, driven from the keyboard, with the function keys you already know.

- **One file, no installer.** A single `MHCommander.exe` of about 640 kB. It runs on
  Windows 10 (1903 and later) and Windows 11 with nothing to install, because it targets
  .NET Framework 4.8, which is part of Windows.
- Copy, move, pack and delete in the background, with progress, pause and a queue.
- F3 viewer for photos (HEIC, WebP, AVIF) and documents (DOCX, ODT, PPTX, EPUB, RTF).
- ZIP archives open like folders; phones and cameras (MTP) show up as drives.
- Search, multi-rename, quick filter, favourites, dark and light mode, 100 to 150 % scaling.

Download and description: <https://www.mhsw.net/mhcommander/>

What changed in each version: [CHANGELOG.md](CHANGELOG.md).

## Build

Requires the .NET SDK on Windows.

```powershell
.\build.ps1
```

The result is `dist\MHCommander.exe`.

## Privacy

The only connection the program makes is one update check at start. It sends the program
name, its version and the Windows build number, nothing else, and can be switched off in
the right-click menu.

## Notes

`PROJECT.md` and `CLAUDE.md` are the working notes of the project, in Czech.

## License

[MIT](LICENSE) - (C) MHSW.NET
