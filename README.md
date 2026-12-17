<div align="center">

<img src="Assets/logo.png" alt="No Name" width="130" />

# Black Cleaner

**A fast, clean, open-source PC cleaner for Windows.**

Part of the **Black Tools** suite by **No Name**.

![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011-black)
![.NET](https://img.shields.io/badge/.NET-10-black)
![License](https://img.shields.io/badge/License-MIT-black)
![Open%20Source](https://img.shields.io/badge/Open%20Source-100%25-success)

</div>

---

## What is Black Cleaner?

Black Cleaner frees up disk space and speeds up your PC by removing junk that is safe to delete — temporary files, browser and app caches, crash dumps, shader caches and the Recycle Bin. It also includes a **Startup Manager** so you can turn auto-start apps on or off and boot faster.

Modern dark interface, does one job and does it well. **No ads, no bundled software, no accounts, no tracking.**

## ✨ Features

- **One-click junk scan & cleanup** — see how much you can free, then clean it.
- **Deep Clean** — files locked by running apps are queued for removal on your next restart (as administrator), so they can be cleaned too.
- **Wide coverage** — Windows temp, Update cache, crash dumps, thumbnails, Recycle Bin, Edge / Chrome / Brave caches, Discord, NVIDIA & DirectX shader caches, Steam, Epic, Spotify, Windows logs and memory dumps.
- **Startup Manager** — enable / disable auto-start programs. Disabling is fully reversible (nothing is uninstalled).
- **Honest reporting** — shows exactly what was freed, what will be removed on restart, and what is still in use.
- **Safe by design** — nothing is deleted until you click, and only cache / temp locations are ever touched.

## 🛡️ Is it safe? (Why this is not a virus)

Short answer: **yes — and you never have to take anyone's word for it.**

- **100% open source.** Every single line of code is in this repository. Read it.
- **No network, no telemetry, no ads.** Black Cleaner never phones home — there is no networking code in the project at all.
- **It only deletes what you choose**, from known cache / temp folders. It does not search your documents or photos, and it never follows folder links out of a cache folder.
- **Two things to know before you click Clean:** the *Recycle Bin* option empties it permanently, and the *Spotify Cache* option may remove songs you downloaded for offline listening. Untick them if you want to keep those.
- **Build it yourself.** You don't have to trust any pre-built file — compile it from this source with the official .NET SDK (see below) and run your own build.

> ℹ️ The ready-made `.exe` is **not code-signed** (signing certificates cost money). So Windows SmartScreen may show a *"Windows protected your PC / unknown publisher"* notice the first time you run it — click **More info → Run anyway**. This is completely normal for independent open-source apps. If you'd rather be 100% certain, just build it from source.

## 📥 Download

- **Ready-to-run build:** [**No Name Downloads**](https://noname-downloads.netlify.app) — one portable `.exe`, no install needed (download password: `noname`).
- **Or build it yourself** — see below.

## 🔧 Build from source

You need the free **[.NET 10 SDK](https://dotnet.microsoft.com/download)** for Windows.

```bash
git clone https://github.com/dontbebetter/black-cleaner.git
cd black-cleaner
dotnet run -c Release
```

To produce a single portable `.exe` that runs on any Windows PC **without** installing .NET:

```bash
dotnet publish -c Release -o dist
```

The finished app is `dist/BlackCleaner.exe`.

## 🧠 How it works

- **UI** — C# + WPF (.NET 10), a custom dark theme, no third-party UI frameworks.
- **Cleaning** — enumerates known cache / temp folders, reports their size, and deletes only the categories you selected. Files held open by running programs can't be deleted while those programs use them, so (as administrator) Black Cleaner queues them for deletion on the next reboot via the Windows `MoveFileEx` API.
- **Startup Manager** — reads the standard `Run` registry keys (HKCU / HKLM) and the Startup folder; disabling an entry *moves* it into a Black Cleaner backup location instead of deleting it, so it is always reversible.

### Project layout

```
BlackCleaner.csproj     project file (.NET 10 WPF)
app.manifest            DPI awareness + supported Windows versions
App.xaml / .cs          app entry point + global error handler
MainWindow.xaml / .cs   main window + UI logic
Services/
  CleanerService.cs     scan, clean, reboot-delete scheduling
  CleanCategory.cs      a cleanable category (name, size, selection)
  StartupService.cs     read / toggle startup entries
  StartupItem.cs        a single startup entry
  NativeMethods.cs      Win32 interop (Recycle Bin, MoveFileEx)
Theme/DarkTheme.xaml    colors, buttons and controls
Assets/                 logo + app icon
```

## 📜 License

[MIT](LICENSE) — free to use, study, modify and share.

---

<div align="center">

Made with 🖤 by **No Name** · part of the **Black Tools** suite

</div>
