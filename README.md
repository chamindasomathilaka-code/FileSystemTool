<h1 align="center">
  <img src="icon.png" width="64" alt="File System Tool icon"/><br/>
  File System Tool
</h1>

<p align="center">
  A fast, lightweight Windows desktop utility for <strong>searching text inside files</strong> and
  <strong>comparing two folder trees</strong> side-by-side — no installation of a runtime required.
</p>

<p align="center">
  <a href="../../releases/latest">
    <img alt="Download Installer" src="https://img.shields.io/github/v/release/CEYSS/FileSystemTool?label=Download%20Installer&style=for-the-badge&logo=windows&color=0078d4"/>
  </a>
  &nbsp;
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%2010%2B-blue?style=for-the-badge"/>
  &nbsp;
  <img alt=".NET" src="https://img.shields.io/badge/.NET-8%20self--contained-purple?style=for-the-badge"/>
</p>

---

## ⬇️ Download & Install

1. Go to the [**Releases**](../../releases/latest) page.
2. Download **`FileSystemToolSetup.exe`**.
3. Run the installer — no admin rights needed (installs per-user by default).
4. Launch **File System Tool** from the Start Menu or Desktop shortcut.

> **Requirements:** Windows 10 (build 17763) or later, x64. No .NET runtime installation needed — the app is fully self-contained.

---

## ✨ Features

### 🔍 Search Tab

| Feature | Details |
|---|---|
| **Folder picker** | Browse, type a path, or drag-and-drop a folder |
| **Keyword search** | Searches inside every file's content |
| **Case-sensitive** toggle | Optional exact-case matching |
| **Whole-word** toggle | Only matches on full word boundaries |
| **File type filters** | Comma-separated glob patterns: `*.cs,*.txt,*.xml`; use `*.*` for all files |
| **Live results** | Matches stream in as files are scanned — no waiting for the scan to finish |
| **Cancel** | Abort a long scan at any time |
| **Reveal / Open** | Right-click or double-click any result to reveal it in Explorer or open in default app |

### ⚖️ Compare Tab

| Feature | Details |
|---|---|
| **Two-folder compare** | Recursively compare all files between two directories |
| **Color-coded status** | Different 🟡 · Only in Left 🔵 · Only in Right 🩷 · Identical 🟢 |
| **Include Subdirectories** toggle | Optionally limit to top-level only |
| **Show Identical** toggle | Hide/show matching files |
| **Reveal in Explorer** | Right-click to reveal either the left or right file |

---

## 🖥️ Screenshots

> _Coming soon — run the app and see for yourself!_

---

## 🔧 Build from Source

**Prerequisites:** [.NET 8 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/CEYSS/FileSystemTool.git
cd FileSystemTool

# Run (Debug)
dotnet run

# Publish self-contained single-file exe
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish
```

### Build the Installer

Requires [Inno Setup 6](https://jrsoftware.org/isdl.php).

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\FileSystemTool.iss
# Output: installer\Output\FileSystemToolSetup.exe
```

---

## 🔐 Security

The following OWASP-aligned controls are in place:

| Control | Implementation |
|---|---|
| **Argument injection** | `explorer.exe` is launched with `ProcessStartInfo.ArgumentList` (never string-interpolated arguments) |
| **Path traversal** | Glob patterns are validated to reject any containing path separators before being passed to `Directory.EnumerateFiles` |
| **Code execution via Open File** | Only extensions on an explicit allowlist (`.txt`, `.cs`, `.json`, …) can be opened; `.exe`, `.bat`, `.cmd` etc. are blocked |
| **Concurrent file mutation** | `FilesAreIdentical` tracks read counts from both streams independently and reports "Different" if they diverge |

---

## 📄 License

MIT © CEYSS
