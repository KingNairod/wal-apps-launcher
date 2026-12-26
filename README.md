# WAL - Apps Launcher for Windows

A macOS-style Launchpad for Windows 10 and 11: a full-screen grid of every installed app, sorted into sections, with instant search.

*(Formerly "Launchpad for Windows".)*

> [!IMPORTANT]
> **📌 Pin WAL to your taskbar. That's how it's meant to be used.**
>
> WAL is built to live on your taskbar, like Launchpad on the Mac dock: **one click opens it, one click (or Esc) closes it.** If you only open it from the Start menu, you're missing the point.
>
> - **Store version:** open Start, find **WAL**, right-click it → **Pin to taskbar**.
> - **GitHub version:** right-click `WAL.exe` → **Show more options → Pin to taskbar**.

## Get it

**Microsoft Store:** https://apps.microsoft.com/detail/9N6HNLHLJL5J (easiest: installs, updates and starts in the background automatically)

**Or download it from GitHub:**

1. Go to **Releases** on the right of this page and download `WAL.zip`.
2. Unzip it anywhere, for example your Documents folder.
3. Double-click `WAL.exe`.
   - Windows may say **"Windows protected your PC"** because the app isn't signed. Click **More info**, then **Run anyway**.
   - If it asks you to install **.NET Desktop Runtime**, click Yes, or get it from https://dotnet.microsoft.com/download/dotnet (version 8 or newer, "Desktop Runtime", x64).
4. **📌 Pin it to your taskbar (don't skip this):** right-click `WAL.exe`, choose **Show more options → Pin to taskbar**. From then on, the taskbar icon is how you open and close WAL.

**Installed from the Store?** Open Start, find **WAL**, right-click it → **Pin to taskbar**.

## Using it

- **Scroll** to browse every app, grouped into sections (AI, Creative, Games and more).
- **Click a section name** at the top to jump to it.
- **Type** to search all apps. Initials work too: "vsc" finds Visual Studio Code.
- **Enter** opens the highlighted app, **arrow keys** move, **Esc** closes.
- **Right-click an app** to move it to another section. Your choice is remembered.
- **Add any program** that isn't listed, like a portable or self-made `.exe`: **Gear → Add app...**, or drag the `.exe` (or a shortcut, `.bat` or `.cmd`) onto the WAL window, or onto `WAL.exe` itself in the GitHub version. Pick a section and it shows up like any other app, with its own icon, in search and Most Used. Right-click it → **Remove from WAL** to take it out.
- **Most Used** at the top shows the apps you open most from WAL (recent use counts more). Right-click an app to remove it from there.
- **Gear button** (top right): change the background (blurred desktop, blurred wallpaper, your own picture, or a solid color), how dark it is, and Most Used options.
- **Click the taskbar icon** to open it, and **click it again** while it's open to close it.
- **Ctrl+Q** fully quits it.

After the first open, it keeps running in the background so it opens instantly.

### Optional: open instantly from startup (GitHub version)

The Store version does this by itself. For the zip version, press **Win + R**, type `shell:startup`, press Enter, and create a shortcut there to `WAL.exe` with ` --background` added after the path in the shortcut's Target box.

### Upgrading from "Launchpad"

WAL keeps its settings in `%LOCALAPPDATA%\WAL` instead of `%LOCALAPPDATA%\Launchpad`. To keep your sections and background, quit the old Launchpad (Ctrl+Q) and copy the files from the old folder into the new one.

## Privacy

WAL collects nothing and makes no network connections. See [PRIVACY.md](PRIVACY.md).

## Building from source

Needs the .NET 8 SDK or newer.

```
dotnet publish WAL.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o build
```

The `packaging` folder holds the MSIX manifest and logos used for the Microsoft Store build.
