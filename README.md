<p align="center"><img src="Assets/Toolbelt-512.png" width="128" alt="Toolbelt"></p>

# Toolbelt

**English** · [Türkçe](README.tr.md)

Toolbelt is a small dock on the edge of your screen with eight everyday tools: clipboard history, a QR and text scanner,
a shelf for files, a colour picker, snippets, phone transfer, dictation and a RAM cleaner. Press **Alt+Q** anywhere, pick a tool, and it is gone again when you are done.

![Clipboard](docs/en-1-clipboard.png)

## Features

- **One shortcut, one dock** – Alt+Q slides the dock out of the screen edge (right, left or bottom; drag it to move it).
  Click a tool or press its number (1, 2, 3…); choose in Settings which tools are on the dock, and the numbers close up. Alt+Q again puts everything away. A tool window fits its content and closes when you click
  elsewhere (the shelf stays open, so you can drag files in from other windows). The dock is the only navigation: no tabs, no main window.
- **Clipboard** – copied text, links, files and images are kept as a history:
  - images side by side as thumbnails, text and links as quiet rows; click an image for a large preview;
  - choosing an item pastes it straight into the window you were in (or just copies it, as you like);
  - search, pin the ones you use often, keep *Recent* and *Pinned* apart, clear with or without the pinned ones;
  - how long to keep the history: until the PC shuts down, 1 / 7 / 30 days, or until you clear it; a limit on items
    and on the space images may take;
  - privacy: copies marked by password managers are never saved; card numbers, IBANs and password-like text are
    hidden and removed after a minute (or never saved); apps you choose are ignored; pause the history for 10 minutes.
- **Scan** – one *Select area* button: a QR code in the area is read, otherwise the text is copied (offline, with the
  OCR engine built into Windows). Also reads the whole screen, the image on the clipboard, an image file or a dropped
  image. A copied screenshot with a QR code is noticed automatically. Links show where they go before you open them;
  Wi-Fi codes show the network and copy the password. *Create QR* turns text, a link or Wi-Fi details into a QR code.
- **Shelf** – drop files on the dock (or the shelf) to hold them while you switch windows, then drag them out into an
  e-mail, a folder, a website or any app. Drag a file to the screen edge and the shelf tab slides out from under the
  dock, even when the dock is hidden. Pictures, videos and documents show previews; select with a box, Ctrl or Shift;
  the files follow the cursor while you drag.
  Nothing is moved or copied by the shelf itself.
- **Colour** – pick any pixel on the screen with a magnifier (HEX, RGB, HSL, recent colours), or pull the 10 main
  colours – a theme – out of the whole screen, an area or an image, with how much of the area each one covers.
  Copy one code, all of them, CSS variables or JSON, or save the palette as a PNG.
- **Snippets** – texts you use often (address, IBAN, a usual reply): write one once, then open the list and click it to
  paste it where you were. Nothing listens to your keyboard; the texts are kept in `snippets.json` on your computer.
- **Phone** – scan the QR code with your phone's camera and a page opens in its browser, no app needed: send photos, files
  and text to the computer (*Downloads\Toolbelt*) and download the files you put out for it. It goes straight over your own
  Wi-Fi, not over the internet and not encrypted, so use it on a network you trust. The page has a new secret address every
  time and is gone when you close the window. On Windows also:
  - **use the computer from the phone** (Android and iPhone, same page, no app): see the screen and tap, scroll, zoom, drag
    and type, or turn the phone into a touchpad. The computer asks first; while it is used, a small bar says so and has a *Stop*
    button. Pictures, touches and typing are encrypted with a key that is only in the QR code. The page itself comes over
    plain http, so the advice stays: a network you trust. The lock screen, administrator questions and programs
    running as administrator stay out of reach.
  - **see and use an Android phone's screen** on the computer (Android 11+, *Wireless debugging* in the developer options,
    paired once with a QR code). Nothing is installed on the phone. It uses [scrcpy](https://github.com/Genymobile/scrcpy),
    downloaded from its GitHub page the first time (about 11 MB).
- **Dictate** – press Alt+W, speak, press it again: what you said is written where you are. A speech model (Whisper, 181 or
  547 MB) is downloaded once from Hugging Face; after that it works without the internet and your voice never leaves the computer.
- **Clean RAM** (Windows) – one click frees memory and a small notice says how much. Choose in Settings what is emptied: the
  memory of programs, Windows' cache, data waiting to be written. Windows asks for administrator permission once per start of Toolbelt.
- **English / Türkçe** – picked from your Windows language on first start; change it in Settings.

![Image preview](docs/en-2-preview.png)
![Scan](docs/en-3-scan.png)
![Shelf](docs/en-4-shelf.png)
![Colour](docs/en-5-color.png)
![Settings](docs/en-6-settings.png)

*Screenshots show sample data made for the README, not real personal files.*

## System requirements

- Windows 10 (1809 or later) or 11, 64-bit
- .NET 10 Desktop Runtime (the installer downloads and installs it if it is missing)
- Memory, measured with the history from the screenshots:

  | State | Working set | Private memory |
  |---|---|---|
  | Waiting in the tray (dock only) | **~10 MB** | ~95 MB |
  | A tool open | ~90–100 MB | ~130 MB |
  | After the tool closes | ~13 MB | ~125 MB |

  A tool's window is built when you open it and thrown away when it closes; the QR and text-reading components are only
  loaded when they are first needed.

## Installation

1. Download `Toolbelt-0.0.4-Setup.exe` from the release page and run it.
2. The installer is not code-signed, so Windows SmartScreen may show *"Windows protected your PC"*.
   Click **More info → Run anyway**.
3. Toolbelt does not start with Windows unless you turn it on in Settings (needed for the clipboard history to work all
   the time). Started with Windows it only sits in the tray: nothing appears until you press Alt+Q.
4. Uninstall from *Settings → Apps*. You choose whether your settings and history should be deleted too.
5. Updates: Toolbelt checks GitHub for a new version once a day (Settings → *General*, on by default) and offers it in
   a small card with the release notes. *Update* downloads, verifies and installs it, then opens Toolbelt again.
   Only the version check request is sent; nothing else.

## Toolbelt on a Mac

- Download `Toolbelt-<version>-Mac-arm64.dmg` (Apple Silicon: M1 and later) or `Toolbelt-<version>-Mac-x64.dmg` (Intel) from the release page,
  open it and drag Toolbelt to Applications. Needs macOS 14 or later.
- Toolbelt has no paid Apple certificate yet, so macOS stops it the first time: choose **Done**, then
  **System Settings → Privacy & Security → Open Anyway**. macOS may ask again after an update.
- ⌃⌥Q opens and closes the dock with Clipboard, Scan, Shelf and Colour; it lives in the menu bar. The shortcut can be changed in its settings.
- Two permissions, only if you want what they are for: **Accessibility** lets Toolbelt paste an item where you were, **Screen Recording** lets it read text,
  codes and colours from the screen. Nothing leaves your Mac. After an update macOS may forget them: switch Toolbelt off and on again there.
- Text is read by macOS itself (Vision), without an internet connection.
- Settings: `~/Library/Application Support/Creaps/Toolbelt`. The Mac version is in `Mac/` (Avalonia, .NET 10); `Mac/package.sh` builds it on a Mac.

## Where settings are stored

- Settings: `%APPDATA%\Creaps\Toolbelt\settings.json`
- Clipboard history: `%APPDATA%\Creaps\Toolbelt\clipboard` (`history.json`, images as PNG plus small thumbnails)
- Error log: `%APPDATA%\Creaps\Toolbelt\error.log`
- Nothing leaves your PC: no account, no cloud, no telemetry.

## Building from source

Requirements: .NET 10 SDK; for the installer also `creaps-pack.exe` from the Creaps Installer (set `CREAPS_PACK`, or keep
the CreapsInstaller repo next to this one).

- `Build.cmd` – builds and puts the app into `App\Toolbelt.exe` (works while Toolbelt is running). Log: `build.log`.
- `Package.cmd` – builds a release and creates `Dist\Toolbelt-0.0.4-Setup.exe` and its `.sha256` with the Creaps Installer
  (settings in `Installer\manifest.json`). Log: `package.log`.

Or by hand: `dotnet build Toolbelt.csproj -c Release`.

## Third-party components

- [ZXing.Net](https://github.com/micjahn/ZXing.Net) – QR and 2D code reading and creation (Apache License 2.0).
- [scrcpy](https://github.com/Genymobile/scrcpy) – the Android screen (Apache License 2.0); not included, downloaded on first use.
- [Whisper.net](https://github.com/sandrohanea/whisper.net) and [whisper.cpp](https://github.com/ggml-org/whisper.cpp) – speech recognition (MIT License); the models are OpenAI's Whisper (MIT License).
- Text reading uses the OCR engine built into Windows (`Windows.Media.Ocr`); which languages it reads depends on the
  languages installed in Windows.
- The installer is the Creaps Installer.
- Mac version: the .NET runtime, Avalonia, SkiaSharp and HarfBuzzSharp (MIT licence) and the font Inter (SIL Open Font License 1.1).

## License

© 2026 Onur AVCI. All rights reserved. See [LICENSE](LICENSE). If you would like to use this software, please ask for
permission.
