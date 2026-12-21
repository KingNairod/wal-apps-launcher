# Launchpad for Windows

A macOS-style Launchpad for Windows 10 and 11: a full-screen grid of every installed app, sorted into sections, with instant search.

## Download and run

1. Go to **Releases** on the right of this page and download `Launchpad.zip`.
2. Unzip it anywhere, for example your Documents folder.
3. Double-click `Launchpad.exe`.
   - Windows may say **"Windows protected your PC"** because the app isn't signed. Click **More info**, then **Run anyway**.
   - If it asks you to install **.NET Desktop Runtime**, click Yes, or get it from https://dotnet.microsoft.com/download/dotnet (version 6 or newer, "Desktop Runtime", x64).
4. To pin it: right-click `Launchpad.exe`, choose **Show more options → Pin to taskbar**.

## Using it

- **Scroll** to browse every app, grouped into sections (AI, Creative, Games and more).
- **Click a section name** at the top to jump to it.
- **Type** to search all apps. Initials work too: "vsc" finds Visual Studio Code.
- **Enter** opens the highlighted app, **arrow keys** move, **Esc** closes.
- **Right-click an app** to move it to another section. Your choice is remembered.
- **Most Used** at the top shows the apps you open most from Launchpad (recent use counts more). Right-click an app to remove it from there.
- **Gear button** (top right): change the background (blurred desktop, blurred wallpaper, your own picture, or a solid color), how dark it is, and Most Used options.
- **Click the icon again** while it's open to close it.
- **Ctrl+Q** fully quits it.

After the first open, it keeps running in the background so it opens instantly.

### Optional: open instantly from startup

Press **Win + R**, type `shell:startup`, press Enter, and create a shortcut there to `Launchpad.exe` with ` --background` added after the path in the shortcut's Target box.

## Building from source

Needs the .NET 6 SDK or newer.

```
dotnet publish Launchpad.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o build
```
