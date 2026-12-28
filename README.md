<h1 align="center">
  <img src="icon.png" width="64" alt="File System Tool icon"/><br/>
  File System Tool
</h1>

<p align="center">
  A fast, lightweight desktop utility for <strong>Windows and macOS</strong>, for <strong>searching text inside files</strong>,
  <strong>comparing two folder trees</strong> side-by-side,
  <strong>copying files with powerful selection filters</strong>, and
  <strong>keeping a folder in sync between a Mac and a Windows PC</strong> — no .NET runtime required.
</p>

<p align="center">
  <a href="../../releases/latest">
    <img alt="Download Installer" src="https://img.shields.io/github/v/release/CEYSS/FileSystemTool?label=Download%20Installer&style=for-the-badge&logo=windows&color=0078d4"/>
  </a>
  &nbsp;
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%2010%2B%20%7C%20macOS%2012%2B-blue?style=for-the-badge"/>
  &nbsp;
  <img alt=".NET" src="https://img.shields.io/badge/.NET-8%20self--contained-purple?style=for-the-badge"/>
  &nbsp;
  <img alt="License" src="https://img.shields.io/badge/license-MIT-green?style=for-the-badge"/>
</p>

---

## ⬇️ Download & Install

### Windows

1. Go to the [**Releases**](../../releases/latest) page.
2. Download **`FileSystemToolSetup.exe`**.
3. Run the installer — no admin rights needed (installs per-user by default).
4. Launch **File System Tool** from the Start Menu or Desktop shortcut.

> **Requirements:** Windows 10 (build 17763) or later, x64. No .NET runtime installation needed — the app is fully self-contained.

### macOS

1. Download **`FileSystemTool-mac-arm64.zip`** (Apple silicon) or **`FileSystemTool-mac-x64.zip`** (Intel).
   If there is no release yet, open the latest run on the [Actions](../../actions) page and download it under _Artifacts_.
2. Unzip it and move **File System Tool** to _Applications_.
3. Open it. The app is not notarized by Apple, so the first time macOS blocks it: go to
   **System Settings → Privacy & Security**, scroll down and click **Open Anyway**.
4. When macOS asks for access to your folders, network volumes or local network, choose **Allow** — syncing needs it.

> **Requirements:** macOS 12 or later.

---

## ✨ Features

### 🔍 Search Tab

| Feature                   | Details                                                                                |
| ------------------------- | -------------------------------------------------------------------------------------- |
| **Folder picker**         | Browse, type a path, or drag-and-drop a folder                                         |
| **Keyword search**        | Searches inside every file's content                                                   |
| **Case-sensitive** toggle | Optional exact-case matching                                                           |
| **Whole-word** toggle     | Only matches on full word boundaries                                                   |
| **File type filters**     | Comma-separated glob patterns: `*.cs,*.txt,*.xml`; use `*.*` for all files             |
| **Live results**          | Matches stream in as files are scanned — no waiting for the scan to finish             |
| **Cancel**                | Abort a long scan at any time                                                          |
| **Reveal / Open**         | Right-click or double-click any result to reveal it in Explorer or open in default app |

### ⚖️ Compare Tab

| Feature                           | Details                                                           |
| --------------------------------- | ----------------------------------------------------------------- |
| **Two-folder compare**            | Recursively compare all files between two directories             |
| **Color-coded status**            | Different 🟡 · Only in Left 🔵 · Only in Right 🩷 · Identical 🟢  |
| **Horizontal scroll**             | Wide result sets scroll horizontally without clipping             |
| **Include Subdirectories** toggle | Optionally limit to top-level only                                |
| **Show Identical** toggle         | Hide/show matching files                                          |
| **Sync L→R / R→L**                | Bulk copy non-identical files in either direction (never deletes) |
| **Reveal in Explorer / Finder**            | Right-click to reveal either the left or right file               |

### 📋 Copy Files Tab

| Feature                           | Details                                                                                                          |
| --------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| **Source & Destination pickers**  | Browse, type, or drag-and-drop folders                                                                           |
| **File type filter**              | Comma-separated glob patterns (e.g. `*.pdf,*.docx`)                                                              |
| **Size filter**                   | Minimum and maximum file size in KB                                                                              |
| **Modified date range**           | Copy only files modified within a date window                                                                    |
| **Created date range**            | Copy only files created within a date window                                                                     |
| **Include Subdirectories** toggle | Recurse into sub-folders or stay top-level                                                                       |
| **Find Files**                    | Scans the source and lists all matching files with File Name, Relative Path, Size, Modified, and Created columns |
| **Per-file checkbox**             | Tick or un-tick individual files before copying                                                                  |
| **Select All / Deselect All**     | Quickly toggle every result at once                                                                              |
| **Copy Selected**                 | Copies chosen files to the destination, preserving relative paths; existing files are overwritten                |
| **Cancel**                        | Abort a long scan at any time                                                                                    |

### 🔄 Auto Sync Tab

Keeps a folder on this computer and a shared folder on another computer in your home network the same, in both directions.

| Feature                       | Details                                                                                                                  |
| ----------------------------- | ------------------------------------------------------------------------------------------------------------------------ |
| **Two-way**                   | New, changed and deleted files on either side are carried to the other                                                   |
| **Works when available**      | Waits while the other computer is off or away, and catches up when it is back                                            |
| **Runs in the background**    | Closing the window keeps syncing; quit from the tray / menu bar icon                                                     |
| **Conflicts keep both**       | If a file was edited on both sides, the newer one keeps the name and the other is saved next to it as a _conflict_ copy  |
| **Deleted files are kept**    | Files removed by syncing are kept for 30 days (**Show Deleted Files**)                                                   |
| **Safety stops**              | Stops and asks if a folder looks emptied or replaced, or if more than half of the files would be deleted                 |
| **Skip files**                | Exclude names or patterns; system clutter such as `.DS_Store` and `Thumbs.db` is always skipped                          |

See [Setting up Auto Sync](#setting-up-auto-sync-between-a-mac-and-a-windows-pc).

---

## 🖥️ Screenshots

> _Coming soon — run the app and see for yourself!_

---

## ❓ Help

### Quick-start by tab

**Search tab**

1. Click **Browse…** (or drag a folder) next to _Folder_.
2. Type a keyword in _Search Text_.
3. Optionally restrict file types (e.g. `*.cs,*.txt`) and toggle _Case Sensitive_ / _Whole Word_.
4. Click **Search**. Results stream in live.
5. Right-click any result to **Reveal in Explorer** or **Open File**, or double-click to jump straight to Explorer.

**Compare tab**

1. Set _Left Folder_ and _Right Folder_.
2. Toggle **Include Subdirectories** (on by default) and **Show Identical Files** as needed.
3. Click **Compare Folders**.
4. Use the colour legend to understand each row's status.
5. Right-click a row to copy a single file left→right or right→left.
6. Use **Sync L→R** or **Sync R→L** to bulk-copy all differing files in one direction.

**Copy Files tab**

1. Set _Source Folder_ (where to copy **from**) and _Dest Folder_ (where to copy **to**).
2. Under **Selection Filters**, narrow down which files you want:
   - _File Types_ — glob patterns such as `*.pdf,*.jpg`; leave as `*.*` for all files.
   - _Min / Max Size_ — enter values in KB; leave blank for no limit.
   - _Modified_ — pick a From/To date; leave blank for any date.
   - _Created_ — same as Modified but based on creation date.
3. Click **Find Files**. Matching files appear in the results grid.
4. Tick or un-tick individual files (or use **Select All** / **Deselect All**).
5. Click **Copy Selected**. Files are copied to the destination, preserving the original sub-folder structure.

### Setting up Auto Sync between a Mac and a Windows PC

One computer shares a folder; the app runs on **the other one only**. Running it on the Mac and sharing from the PC is the usual choice.

**1. Share the folder on the Windows PC**

1. Right-click the folder → **Properties** → **Sharing** → **Advanced Sharing…**, tick **Share this folder**.
2. Click **Permissions** and allow **Change** for your Windows user.
3. Make sure your home network is set to **Private** (Settings → Network & internet).
4. Note the PC's name (Settings → System → About), the share's name, and your Windows user name.

**2. Start syncing on the Mac**

1. Open the **Auto Sync** tab and choose the folder on the Mac under _This computer_.
2. Under _Other computer_ enter `smb://windows-user@pc-name/ShareName`, optionally followed by `/a/subfolder`.
   If the name is not found, try `pc-name.local` or the PC's IP address.
3. Click **Start Syncing**. macOS asks for the Windows password; tick **Remember this password** so it can reconnect by itself.

**Or the other way round:** turn on **File Sharing** on the Mac (System Settings → General → Sharing; under _Options_ enable your account for Windows sharing), run the app on the PC and enter `\\mac-name\ShareName`. Open that address once in Explorer first and save the password.

**Good to know**

- The app must be running to sync. To start it with the computer, add it to **System Settings → General → Login Items** (Mac) or to the `shell:startup` folder (Windows).
- Local changes sync within seconds; changes on the other computer are noticed at the _Check every_ interval.
- Files that are open and locked are skipped and retried.
- Names Windows does not allow (such as `a:b.txt`), links, and empty folders are not synced.
- Each synced folder contains a hidden `.filesystemtool-sync` folder. Leave it there: it is how the app recognises the folder.
- Syncing is not a backup.

### Tips & tricks

- **Drag and drop** — you can drag a folder directly onto any folder path text box.
- **Enter key** — pressing Enter in the Search folder or keyword box starts the search immediately.
- **Resizable columns** — drag any column header border to resize; click a header to sort.
- **Wide results** — both the Compare and Copy grids scroll horizontally when column content is wide.
- **Binary files** — the Search tab automatically skips binary and unreadable files.

### Troubleshooting

| Problem                                             | Solution                                                                                                                                                         |
| --------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| _"Opening files with extension … is not permitted"_ | The app only opens a safe set of text/document extensions for security reasons. Use **Reveal in Explorer** to open the file with its associated program instead. |
| Search returns no results                           | Make sure the folder path is correct, the keyword is not empty, and the file type pattern matches your files (try `*.*`).                                        |
| Compare shows nothing                               | Verify that both folder paths exist and that you haven't filtered out all files with checkbox options.                                                           |
| Auto Sync keeps _waiting for the other computer_    | Check that the other computer is awake and the address opens in Finder (**Go → Connect to Server**) or Explorer. On a Mac also check **System Settings → Privacy & Security → Local Network**. After a wrong password, click **Sync Now** to be asked again. |
| Copy produces errors                                | Check that you have write permission to the destination folder. The error list in the summary dialog shows per-file failure reasons.                             |

---

## 🔧 Build from Source

**Prerequisites:** [.NET 8 SDK](https://dotnet.microsoft.com/download)

```bash
git clone https://github.com/CEYSS/FileSystemTool.git
cd FileSystemTool

# Run (Windows, macOS or Linux)
dotnet run

# Run the tests
dotnet test tests/FileSystemTool.Tests
```

### Build the Mac app

On a Mac:

```bash
packaging/build-mac.sh
# Output: dist/FileSystemTool-mac-arm64.zip and dist/FileSystemTool-mac-x64.zip
```

### Build for Windows

```powershell
dotnet publish FileSystemTool.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish
```

### Build the Installer

Run the Windows build above first. Requires [Inno Setup 6](https://jrsoftware.org/isdl.php).

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\FileSystemTool.iss
# Output: installer\Output\FileSystemToolSetup.exe
```

---

## 🔐 Security

The following OWASP-aligned controls are in place:

| Control                          | Implementation                                                                                                                        |
| -------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| **Argument injection**           | `explorer.exe` is launched with `ProcessStartInfo.ArgumentList` (never string-interpolated arguments)                                 |
| **Path traversal**               | Glob patterns are validated to reject any containing path separators; copy destinations are verified to remain inside the target root |
| **Code execution via Open File** | Only extensions on an explicit allowlist (`.txt`, `.cs`, `.json`, …) can be opened; `.exe`, `.bat`, `.cmd` etc. are blocked           |
| **Concurrent file mutation**     | `FilesAreIdentical` tracks read counts from both streams independently and reports "Different" if they diverge                        |

---

## 💛 Support the Project

File System Tool is free and open-source. If it saves you time, consider supporting its development:

| Platform               | Link                                                                                                 |
| ---------------------- | ---------------------------------------------------------------------------------------------------- |
| ☕ **Buy Me a Coffee** | [buymeacoffee.com/](https://buymeacoffee.com/) ← _add your username_                                 |
| 🍵 **Ko-fi**           | [ko-fi.com/](https://ko-fi.com/) ← _add your username_                                               |
| 💖 **GitHub Sponsors** | [github.com/sponsors/chamindasomathilaka-code](https://github.com/sponsors/chamindasomathilaka-code) |
| 💸 **PayPal**          | [paypal.me/](https://paypal.me/) ← _add your PayPal.Me link_                                         |

> To set up these platforms: create an account on the service of your choice, then replace the placeholder links above with your personal donation URL.

Even a star ⭐ on this repository means a lot — thank you!

---

## 📄 License

```
MIT License

Copyright (c) 2024 CEYSS

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

This is free software. You may use, modify, and distribute it for any purpose (including commercial) at no cost, under the terms of the MIT License above.
