# Hayami

**Screenshots at a glance — and on your clipboard in one keystroke. For Mac and Windows.**

[日本語](README.ja.md)

Hayami is a small, free image viewer made for screenshots, **for both Mac and Windows**.
It shows a folder as a grid of tiles, newest first, and lets you copy **the image itself**, **the file**, or **its path** right from the grid —
so you can paste a screenshot into a chat, an email, a document, or an AI assistant without opening anything else.
You can also tidy up as you look: move screenshots to the Trash, sort them into folders, and rename them.

<p align="center">
  <img src="docs/images/hayami-mac-en.png" width="720" alt="Hayami on the Mac"><br>
  <sub>Mac</sub>
</p>
<p align="center">
  <img src="docs/images/hayami-windows-en.png" width="720" alt="Hayami on Windows"><br>
  <sub>Windows</sub>
</p>

*Hayami* (早見) is Japanese for "a quick look". It is a sister app of [Nakami](https://github.com/synchrium/Nakami) ("contents") and [Mitame](https://github.com/synchrium/Mitame) ("how things look").

> [!NOTE]
> Hayami has been tested on one Mac and two Windows PCs so far (see [Tested setups](#tested-setups)).
> If you try it, please tell us how it went in [Issues](https://github.com/synchrium/Hayami/issues) — it helps a lot.

## Why Hayami?

Copying a screenshot is surprisingly fiddly.
In both the Mac Finder and Windows File Explorer, ⌘C / Ctrl+C **copies only the file**.
To copy the picture itself, you have to open it in Preview or Photos and copy it again.
Hayami puts all three kinds of copy one keystroke away:

| Copies | Mac | Windows | Paste it into… |
| --- | --- | --- | --- |
| **The image itself** | ⌘C | Ctrl+C | Chat apps, mail, Word, claude.ai, … — it arrives as a picture |
| **The file** | ⇧⌘C | Ctrl+Alt+C | The Finder / File Explorer (makes a copy), or as an attachment in mail and chat apps |
| **The path** | ⌥⌘C | Ctrl+Shift+C | A terminal, or an AI coding assistant such as Claude Code that reads images from a path |

The path shortcut matches the Finder (⌥⌘C) on the Mac and File Explorer (Ctrl+Shift+C) on Windows.
On both, the single keys `y` (image), `Y` (file), and `c` (path) work too.

## Features

- **Opens your screenshots folder** — on the Mac, the place you chose in ⇧⌘5 → Options (or the Desktop); on Windows, Pictures → Screenshots. Newest first
- **New screenshots appear by themselves** — Hayami watches the folder, shows a new screenshot at the top, and selects it, ready to copy
- **Copy the image, the file, or the path** — one keystroke each (see above)
- **Copy with a shadow** — adds a Mac-style window shadow and puts the result straight on the clipboard (⌃⌘C on the Mac, Ctrl+Shift+Alt+C on Windows).
  Works on screenshots you already have, including ⇧⌘4 area captures. Nothing is saved, so you can paste it right away.
  To keep it as a file, right-click and choose Save with Shadow: `name_shadow.png` appears next to it (the original stays as it is).
  Images that already have a shadow (transparent corners) don’t get a second one (since v0.5)
- **Crop and paste right away** — while zoomed, press **T** to show a crop frame. Drag the handles, then press **Return / Enter** to copy,
  or **⇧Return / Shift+Enter** to copy with a shadow. To keep it as a file, press **⌘S / Ctrl+S** (`name_crop.png`),
  or **⇧⌘S / Ctrl+Shift+S** to add a shadow too (`name_crop_shadow.png`). The frame stays after copying or saving, so you can adjust and go again.
  The original image is never changed. Handy for manuals and documents (since v0.5)
- **Mark up** — while zoomed, press **E** to add numbers, boxes, ovals, arrows and text. Numbers count up by themselves (123, ABC or abc).
  Eight colors, dashed lines and a white outline. Press **Return / Enter** to copy and paste right away (**⇧Return / Shift+Enter** adds a shadow).
  The original is not changed; your work is saved as `name.hayami.png`. Images with a **pen badge** in the grid **can be edited again any time**, on Mac or Windows (since v0.7)

  <img src="docs/images/hayami-markup-ja.png" width="640" alt="Adding numbers, a box, an arrow and text (Japanese UI)">
  <img src="docs/images/hayami-markup-list-ja.png" width="640" alt="A marked-up image shows a pen badge in the grid (Japanese UI)">

  > `name.hayami.png` also **contains the image from before your markup**, so that you can edit it later. To share it, copy or drag it from Hayami
  > (only the marked-up picture is passed on). Sending the file itself from Finder / Explorer also sends the original.
- **Select several** — ⌘/Ctrl-click, ⇧-click, ⇧ + arrow keys, or Select All. File and path copies include everything you selected
- **Drag to other apps** — drag one or many tiles. Dragging **copies** by default, so the original stays where it is.
  To **move** instead, hold ⌘ (Mac) or Shift (Windows) *before* you start dragging
- **Move to Trash** — clean up screenshots you no longer need right where you are (⌘⌫ on the Mac, Delete on Windows; one or many at once). Made a mistake? ⌘Z / Ctrl+Z puts them back. Folders are never moved to the Trash
- **Tidy up as you look** — create a new folder (⇧⌘N / Ctrl+Shift+N), drag images onto a folder tile to move them in, and rename with F2. All of them can be undone with ⌘Z / Ctrl+Z
- **Favorite folders** — add folders you use often with ⌘D / Ctrl+D, and open them with **keys 1–9**
- **Sort as you look** — press **⇧1–9** / **Shift+1–9** to move the selected images into that favorite folder (since v0.4)
- **Folders inside folders** — subfolders appear as tiles at the top. Open them and go back up; the current location is shown at the bottom (Mac) or the top (Windows) of the window
- **Include subfolders** — the stacked-squares button in the toolbar lists images from the folders inside, too. Group them under a heading per folder, or mix them all. Drag onto a heading to move images into that folder (since v0.8)
- **Videos in the grid** — videos show ▶ and their length. Filter with **All / Photos / Videos** (since v0.8)
- **Play videos** — in the large view. **Shift+Space** pauses, **Shift+← →** skips 10 seconds, **↑ ↓** changes the volume and **m** turns sound on / off (remembered). Videos of a minute or longer **resume where you left off** (press **0** to start over). The video file is never changed (since v0.8; [some formats need extra software](#what-you-need-to-play-videos))
- **Take a screenshot** — press **x** (or the camera button; ⌥⌘S on the Mac). The Mac lets you drag to choose the area, Windows opens the Snipping Tool. The new picture appears at the top, already selected, ready to copy. The first time on the Mac, allow Screen Recording when asked, then reopen Hayami (since v0.9)
- **Take one into the open folder** — **⇧x** / **Shift+X** puts the screenshot in the folder you have open instead of the capture folder. ⌘Z / Ctrl+Z undoes it (moves it to the Trash) (since v1.0)
- **The capture folder (`0`)** — **0** opens the folder where screenshots are saved, and **⇧0** moves the selected images into it. By default it is the same place your system uses (⇧⌘5 → Options on the Mac, Pictures → Screenshots on Windows); you can change it in Settings (since v0.9)
- **Favorites list** — press **b** to open a list of your favorite folders in the middle of the window. Choose with `j` `k` or ↑ ↓, open with Return, or move the selected images there with ⇧Return. **/** narrows the list down, **0–9** jump straight to one (since v0.9)
- **Favorites on the left** — **⇧B** shows your favorite folders on the left. Drop photos on one to move them there, or hold ⌥ (Mac) / Ctrl (Windows) to copy (since v1.0)
- **Tag photos** — press **t** (⇧T while zoomed) to add or remove tags, then click a tag above the grid to show only those photos. Tags are stored inside the JPEG or PNG in a standard format (XMP), so other software that supports it can read them. The picture itself is not changed. For HEIC, Hayami makes a separate JPEG and tags that (since v1.0)
- **Drop photos and videos in** — drag them from another app or folder into the window to copy them into the open folder (since v1.0)
- **Convert to JPEG** — right-click a HEIC or other photo to copy or save it as JPEG. The original is kept (since v1.0)
- **Switch the view with one key** — **v** cycles All → Photos → Videos (⇧V goes back), **u** turns "include subfolders" on and off (since v0.9)
- **Full screen** — **F11** on Windows (on the Mac, the green button or fn+F). While zoomed, photos and videos fill the screen; Esc or F11 brings you back (since v0.9)
- **Zoom** — see one image large; step through the folder, zoom in and out, view at actual size, or **rotate it for viewing** (the file is not changed)
- **Info** — file size, dimensions, dates, camera details (EXIF), location (GPS) with **Open in Maps**, and text embedded in PNGs
- **Sort** — newest, oldest, by name, or by name reversed
- **Tile size** — a slider, or ⌘/Ctrl + plus / minus
- **Appearance** — follow the system, light, or dark
- **Interface size** — make file names, the info panel and other text larger, separately from the tiles (⌃⌘+ / ⌃⌘− on the Mac, Ctrl+Alt+ + / − on Windows) (since v0.6)
- **Settings window and key list** — open Settings with ⌘, / Ctrl+, (or the gear button on Windows). Forgot a key? ⌘/ / F1 shows a searchable list (since v0.6)
- **Keyboard first** — arrow keys or `h` `j` `k` `l`, and single keys for everything (see [Keys](#keys))
- **Fast** — thumbnails come from Quick Look on the Mac (the same as the Finder) and from the same system as File Explorer on Windows, and only the visible ones are loaded
- **English and Japanese**
- **No data collection** — Hayami never sends your images or folder information anywhere. It only goes online for these two things:
  - **Update notices** (since v0.3): once a day, Hayami checks GitHub for a new version and shows a bar at the top of the window if there is one.
    It sends only the app name. You can turn this off (Settings, in the Other tab)
  - **Open in Maps**: only when you click it, opens Apple Maps on the Mac or Google Maps on Windows

## Requirements

- **Mac**: macOS 14 Sonoma or later, with Apple silicon or an Intel processor
- **Windows**: Windows 11 (x64 or Arm). You do not need to install .NET — everything it needs is inside the exe

### What you need to play videos

Nothing extra is needed to list videos. To play them inside Hayami (not included — install only if you want it):

- **Windows**: install [VLC](https://www.videolan.org/), **the same kind as your Hayami**: **64-bit (x64)** on most PCs, ARM64 if you use the Arm version of Hayami. The VLC site may offer the 32-bit installer, so check. Without VLC you can still open videos in your default app
- **Mac**: mp4, mov and similar play as they are. Formats macOS can’t read, such as mpg / VOB from DVD camcorders or AVCHD (MTS), play if [ffmpeg](https://ffmpeg.org/) is installed (`brew install ffmpeg` with Homebrew)

Whether a video plays depends on its format.

### Tested setups

| Machine | OS | Result |
| --- | --- | --- |
| MacBook Air (M1) | macOS 27.2 | Works, including a screenshots folder in iCloud Drive |
| Windows PC (x64) | Windows 11 | Works, including a folder with 888 screenshots |
| Windows in VMware Fusion (Arm) | Windows 11 | Works |

Not tested yet: macOS 14–26, Intel Macs, Windows 10.
If you try one of these, please [let us know](https://github.com/synchrium/Hayami/issues).

## Install

Download the file you need from the [Releases page](https://github.com/synchrium/Hayami/releases) (the newest one is at the top).

| For | File |
| --- | --- |
| Mac (Apple silicon and Intel) | `Hayami-x.y.dmg` |
| Windows (most PCs, Intel / AMD) | `Hayami-x.y-windows-x64.zip` |
| Windows (Arm PCs) | `Hayami-x.y-windows-arm64.zip` |

### Mac

1. Double-click the dmg file to open it.
2. **Drag `Hayami` onto the `Applications` folder on the right.**
3. Click ⏏ next to "Hayami" in the Finder sidebar to eject it. You can then delete the dmg file.

#### Opening Hayami for the first time (Mac)

Since v1.0, Hayami is **notarized** by Apple (automatically checked for malicious software).
The first time you open it, macOS may ask you to confirm an app downloaded from the internet. Click **Open**.
You no longer need to allow it in System Settings, as you did up to v0.9.

### Windows

1. Right-click the zip file, choose **Extract All**, and extract it anywhere you like (for example, inside `Documents`).
2. Double-click `Hayami.exe` inside. There is nothing to install.
3. To open it from the Start menu or the taskbar, right-click `Hayami.exe` → **Show more options** → **Pin to Start** (or **Pin to taskbar**).

#### Opening Hayami for the first time (Windows)

Hayami is not code-signed (that requires a paid certificate), so the first time you open it,
you may see **"Windows protected your PC"** (Microsoft Defender SmartScreen).

1. Click **More info**.
2. Click **Run anyway**.

After this, Hayami opens normally.

> [!TIP]
> On a work PC, please follow its rules about running apps you installed yourself.

### Updating to a new version

When a new version is out, Hayami shows a notice at the top of the window (since v0.3). Click **View** to open the release page and download it.
Quit Hayami first. On the Mac, open the new dmg file, drag Hayami onto `Applications`, and click **Replace**. On Windows, replace the old `Hayami.exe` with the new one.
Your settings (last folder, sort order, tile size, appearance) are kept.
On Windows, SmartScreen may ask again.

## How to use

Hayami opens the folder you used last time. The first time, it opens your screenshots folder.

- **Open another folder**: the folder button in the toolbar (on the Mac, also ⌘O; ⇧⌘O goes back to your screenshots folder)
- **Enter a folder and go back up**: double-click a folder tile (or press Return / Enter). To go up, use the ↑ button, ⌘↑ or delete on the Mac, or Alt+↑ or Backspace on Windows. You can also click a name in the location bar
- **Copy**: select a tile and press one key ([see above](#why-hayami)). You can also right-click a tile
- **Zoom**: double-click a tile or press Return / Enter. Press Esc to go back to the grid
- **Info**: press `i` (on the Mac, also ⌘I) or the ⓘ button in the toolbar to show it on the right
- **Move to Trash**: select tiles and press ⌘⌫ on the Mac or Delete on Windows (or right-click). It works while zoomed, too.
  If you made a mistake, press ⌘Z / Ctrl+Z to put them back where they were (on the Mac, **Put Back** in the Finder's Trash is not available, so drag the file back to its folder instead).
  In places without a Trash, such as network folders, Hayami asks before deleting
- **New folders and moving**: press ⇧⌘N / Ctrl+Shift+N and type a name to create a folder. Drag images onto a folder tile to move them into it (one or many at once).
  Dragging to other apps still copies, as before
- **Rename**: select a tile and press F2 (fn+F2 on some Mac keyboards), or right-click. The name is selected up to the extension
- **Favorite folders**: in the folder you have open, press ⌘D / Ctrl+D (or use the ☆ button in the toolbar). Open them from the ☆ menu or with **keys 1–9**.
  Your screenshots folder is number 1 at first. To remove a folder, do the same thing again in that folder
  You can drag to reorder them in Settings (keys 1–9 follow that order).
- **Sort as you look**: select images and press **⇧1–9** (**Shift+1–9** on Windows) to move them into that favorite folder.
  You can move several at once, or use **Move Selected Images To** in the ☆ menu. Undo with ⌘Z / Ctrl+Z

> [!TIP]
> **Want new screenshots to show up right away? (Mac)**
> After you take a screenshot, macOS shows a small preview in the corner of the screen and saves the file only after it disappears (about 5 seconds).
> To save it immediately, press ⇧⌘5 → **Options** and turn off **Show Floating Thumbnail**.

### Keys

Keys without ⌘ / Ctrl are the same on the Mac and on Windows.

| Key | In the grid | While zoomed |
| --- | --- | --- |
| ← → ↑ ↓ / `h` `j` `k` `l` | Move (hold to keep moving; ⇧ + arrows selects a range) | Previous / next image |
| `n` / `p` | | Next / previous image |
| `gg` / `G`, Home / End | First / last (⇧ Home / End selects a range) | First / last image |
| Return / Enter, Space | Zoom (or enter a folder) | Back to the grid |
| Esc | Clear the selection | Back to the grid |
| delete / Backspace | Go up a folder | Back to the grid |
| `y` / `Y` / `c` | Copy the image / file / path | Same |
| Shift+Space | | Play / pause a video |
| Shift+← → | | Skip a video 10 seconds back / forward |
| `0` | Open the capture folder | Start the video over |
| ↑ ↓ / `m` | | Video volume / sound on or off (on a video, ↑ ↓ change the volume instead of moving) |
| `o` | Open in the default app | Open in the default app |
| `i` | Show / hide info | Show / hide info |
| `s` / `S` | Next / previous sort order | Next / previous sort order |
| `r` | Reload | Rotate right (`R` rotates left) |
| `t` | | Crop (press again or Esc to stop) |
| `e` | | Mark up (Esc to finish) |
| `z` / `Z` | Bigger / smaller tiles | |
| `+` / `-` | | Zoom in / out |
| `0` / `f` | | Actual size / fit to window |
| `1`–`9` | Open a favorite folder | Same |
| ⇧`1`–`9` | Move the selected images into a favorite folder | Shift+`1`–`9` |
| ⇧`0` | Move the selected images into the capture folder | |
| `x` / ⌥⌘S | Take a screenshot | Take a screenshot (not while cropping or marking up) |
| ⇧`x` | Take a screenshot into the open folder | Same |
| `b` | Favorites list | Favorites list |
| `v` / `V` | Next / previous: All, Photos, Videos | |
| `u` | Include subfolders on / off | |
| `t` / ⇧`T` | Add / remove tags | ⇧`T` only (`t` crops) |
| ⇧`B` | Show / hide favorites on the left | Same |
| F11 | Full screen (Windows) | Full screen (Windows) |

Keys with ⌘ / Ctrl:

| Action | Mac | Windows |
| --- | --- | --- |
| Copy the image / file / path | ⌘C / ⇧⌘C / ⌥⌘C | Ctrl+C / Ctrl+Alt+C / Ctrl+Shift+C |
| Copy with a shadow | ⌃⌘C | Ctrl+Shift+Alt+C |
| Copy the crop / copy it with a shadow (while cropping) | Return / ⇧Return (also ⌘C / ⌃⌘C) | Enter / Shift+Enter (also Ctrl+C / Ctrl+Shift+Alt+C) |
| Save the crop / save it with a shadow (while cropping) | ⌘S / ⇧⌘S | Ctrl+S / Ctrl+Shift+S |
| Copy the marked-up image / with a shadow (while marking up) | Return / ⇧Return | Enter / Shift+Enter |
| Save / save with a shadow (while marking up) | ⌘S / ⇧⌘S | Ctrl+S / Ctrl+Shift+S |
| Undo / redo (while marking up) | ⌘Z / ⇧⌘Z | Ctrl+Z / Ctrl+Y |
| Select all | ⌘A | Ctrl+A |
| Bigger / smaller / default tiles (zoom level while zoomed) | ⌘+ / ⌘− / ⌘0, pinch, ⌘ + scroll | Ctrl++ / Ctrl+− / Ctrl+0, Ctrl + mouse wheel |
| Zoom to fit (while zoomed) | ⌘9 | `f` |
| Rotate right / left (while zoomed) | ⌘R / ⌘L | Ctrl+R / Ctrl+L |
| Go up a folder | ⌘↑ | Alt+↑ |
| Move to Trash | ⌘⌫ | Delete |
| Undo (Move to Trash, move, rename) | ⌘Z | Ctrl+Z |
| New folder | ⇧⌘N | Ctrl+Shift+N |
| Rename | F2 | F2 |
| Add to / remove from Favorites | ⌘D | Ctrl+D |
| Info | ⌘I | |
| Reload (in the grid) | ⌘R | |
| Open a folder / your screenshots folder | ⌘O / ⇧⌘O | |
| Interface size: larger / smaller / default | ⌃⌘+ / ⌃⌘− / ⌃⌘0 | Ctrl+Alt+ + / Ctrl+Alt+− / Ctrl+Alt+0 |
| Settings | ⌘, | Ctrl+, |
| Key list | ⌘/ or `?` | F1, Ctrl+/ or `?` |

## Feedback

Hayami keeps growing with your feedback. Please feel free to open an [issue](https://github.com/synchrium/Hayami/issues):

- Whether it works on your Mac or PC (please include the model and OS version)
- Bugs, or anything that was confusing
- Ideas: what would make copying screenshots even easier?

## Build from source

### Mac

You need Xcode 27 or later.

1. Clone this repository and open `Hayami.xcodeproj`.
2. In **Signing & Capabilities**, choose your own team for the Hayami target.
3. Press ⌘R.

To make a build for distribution (ad hoc signed, Universal), run the script below. Releases add `--notarize`, which signs with a Developer ID and has Apple notarize the app, and are then packaged with `Scripts/build-dmg.sh --notarize`.

```sh
Scripts/build-dist.sh
```

### Windows

The Windows version lives in `Windows/` (C# and WPF, .NET 10). You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
cd Windows
dotnet run --project Hayami
```

It also builds on the Mac and Linux (it runs on Windows). To make the same single exe as the releases (x64 and arm64, no .NET install needed), run this on a Mac:

```sh
Windows/Scripts/build-dist.sh
```

## License

[MIT License](LICENSE).

The Windows version uses [LibVLCSharp](https://code.videolan.org/videolan/LibVLCSharp) (LGPL-2.1-or-later) to play videos. See [THIRD-PARTY-NOTICES](Windows/THIRD-PARTY-NOTICES.txt).

Hayami is provided "as is", without warranty of any kind. The author is not liable for any damages arising from its use.
See [LICENSE](LICENSE) for details.
