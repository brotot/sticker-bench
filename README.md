<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/logo-dark.svg">
  <img src="docs/images/logo-light.svg" alt="Sticker Bench" width="460">
</picture>

**Design labels on your PC or Mac and print them on a NIIMBOT label printer over Bluetooth.**<br>
No phone, no account, no driver.

[![Download](https://img.shields.io/badge/Download-Latest_release-1FA5A8?style=flat-square)](../../releases/latest)
[![Changelog](https://img.shields.io/badge/What's_new-Changelog-0E5866?style=flat-square)](CHANGELOG.md)
[![MIT license](https://img.shields.io/badge/License-MIT-F28066?style=flat-square)](LICENSE)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10_%7C_11-0078D4?style=flat-square)
![macOS 14 or later](https://img.shields.io/badge/macOS-14_or_later-444444?style=flat-square&logo=apple&logoColor=white)
![.NET 9](https://img.shields.io/badge/.NET-9-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Bluetooth LE](https://img.shields.io/badge/Bluetooth-LE-0082FC?style=flat-square&logo=bluetooth&logoColor=white)

[Get started](#-get-started) · [Features](#-features) · [Spreadsheets](#-print-from-a-spreadsheet) · [Printers](#-supported-printers) · [Development](#-development)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/editor-dark.png">
  <img src="docs/images/editor-light.png" alt="The Sticker Bench editor with a label holding a QR code and two lines of text" width="860">
</picture>

</div>

<details open>
<summary><b>📕 Table of contents</b></summary>

- 💡 [What is Sticker Bench?](#-what-is-sticker-bench)
- 🚀 [Get started](#-get-started)
- ✨ [Features](#-features)
- 📊 [Print from a spreadsheet](#-print-from-a-spreadsheet)
- 📐 [Label shapes](#-label-shapes)
- 📡 [Roll detection](#-roll-detection)
- 🔌 [Supported printers](#-supported-printers)
- 🔄 [Updates and firmware](#-updates-and-firmware)
- 🔒 [Privacy](#-privacy)
- 🔎 [How it works](#-how-it-works)
- 🔧 [Development](#-development)
- 🙌 [Credits](#-credits)
- 📄 [License](#-license)

</details>

## 💡 What is Sticker Bench?

NIIMBOT's small label printers are meant to be used from a phone. Sticker Bench lets you use them from Windows or a Mac instead: lay out a label with a mouse and keyboard, see the exact dots that will print, and send it straight to the printer. It reads the chip in the loaded roll, so the label on screen already matches the one in the printer.

<div align="center">
<img src="docs/images/printed.jpg" alt="Three printed labels, each with a QR code, a product name, a size and a price" width="860"><br>
<sub>Three rows of a spreadsheet, printed in one go on a D11.</sub>
</div>

## 🚀 Get started

1. Download the app from the [latest release](../../releases/latest):

   | Your computer | File |
   |---|---|
   | Windows 10 or 11 | `StickerBench.exe`, which runs by itself with nothing to install |
   | Mac with Apple silicon (M1 or later) | `StickerBench-mac-apple-silicon.zip` |
   | Mac with an Intel processor | `StickerBench-mac-intel.zip` |

   On a Mac, open the zip and drag **Sticker Bench** to your Applications folder. **Apple menu > About This Mac** shows which kind you have.
2. Turn the printer on and open the app. There's no need to pair the printer first. On a Mac, press **Connect** the first time and allow Bluetooth when macOS asks.
3. Add text, a code or a picture, then press **Print**.

> [!TIP]
> Printer not found? Close the NIIMBOT app on your phone. The printer accepts only one connection at a time.

> [!NOTE]
> The Windows app isn't code-signed, so Windows may show a warning the first time you open it.

## ✨ Features

| | |
|---|---|
| 🔤 **Text that fits** | Sizes itself to its box, or set the size yourself |
| 🔳 **Codes and pictures** | QR codes, Code 128 barcodes, photos and logos |
| 📍 **Alignment** | Six buttons line an item up on the label, or on its own side or circle |
| 👀 **Exact preview** | Shows every dot the printer will print |
| 📡 **Knows your roll** | Sets the label size from the roll's chip and counts the labels left |
| 📊 **Spreadsheets** | Prints one label per row of an Excel or CSV file |
| 🔋 **Printer status** | Battery level, plus a bolt while the charger is connected (D11 only) |
| 💾 **Saved labels** | One `.label` file holds the whole design, pictures included |

<details>
<summary><b>Keyboard shortcuts</b></summary>

On a Mac, use <kbd>⌘</kbd> instead of <kbd>Ctrl</kbd>. Redo is <kbd>Shift</kbd> + <kbd>⌘</kbd> + <kbd>Z</kbd>.

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd> + <kbd>N</kbd> / <kbd>O</kbd> / <kbd>S</kbd> | New, open, save |
| <kbd>Ctrl</kbd> + <kbd>P</kbd> | Print |
| <kbd>Ctrl</kbd> + <kbd>L</kbd> / <kbd>E</kbd> / <kbd>R</kbd> | Align left, center, right |
| <kbd>Ctrl</kbd> + <kbd>D</kbd> | Duplicate the selected item |
| <kbd>Ctrl</kbd> + <kbd>Z</kbd> / <kbd>Y</kbd> | Undo, redo |
| Arrow keys | Nudge by 0.25 mm, or by 1 mm with <kbd>Shift</kbd> |
| <kbd>Delete</kbd> | Delete the selected item |

</details>

## 📊 Print from a spreadsheet

<div align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/spreadsheet-dark.png">
  <img src="docs/images/spreadsheet-light.png" alt="A bakery price label filled in from the selected row of a spreadsheet" width="860">
</picture>
</div>

1. Choose an Excel or CSV file, or drop one on the window. The first row holds the column names.
2. Select a text, QR code or barcode item and press **Insert a column**. It adds a tag such as `{Price}`.
3. Click a row to preview it, and untick any you don't want.
4. Press **Print**.

- Values appear as Excel shows them, and the first sheet with rows is used.
- Edit and save the file, and the app reads it again.
- If a run stops partway, the rows that printed are unticked, so you can carry on from there.
- The file stays on your computer.

## 📐 Label shapes

<table>
<tr>
<td width="50%" align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/cable-dark.png">
  <img src="docs/images/cable-light.png" alt="A folding cable label with the same text on both sides">
</picture><br>
<b>Cable labels</b><br><sub>Two sides that fold around a cable</sub>
</td>
<td width="50%" align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/round-dark.png">
  <img src="docs/images/round-light.png" alt="A pair of round stickers with the same text on both">
</picture><br>
<b>Round stickers</b><br><sub>Printed in pairs, side by side</sub>
</td>
</tr>
</table>

<div align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/wide-dark.png">
  <img src="docs/images/wide-light.png" alt="A 50 by 30 mm label for a B1 with a title, a QR code and two lines of text" width="640">
</picture><br>
<b>Wide labels</b><br><sub>For the B1, B21 and other wide printers</sub>
</div>

Plain labels, folding tags and jewelry tags work too, and you can enter a custom size. On labels with two sides, print the same design on both or make each one different.

Printers don't always reach the edges: a D11 covers the middle 12 mm of a label, and a B1 the middle 48 mm. The preview shades what won't print.

## 📡 Roll detection

The chip in a roll holds a product code, not a size. The rolls found in NIIMBOT's online designs for the D11 are [built in](src/Labels/d11-rolls.json), so those work offline.

For any other roll, including those for wide printers, the app looks the size up in NIIMBOT's online catalogue the first time it sees it. It sends only the product code, then remembers the answer.

## 🔌 Supported printers

| Printer | Prints up to | Status |
|---|---|---|
| **D11** | 12 mm | ✅ Tested with Sticker Bench |
| D110, D110_M, D11_H | 12 mm | 🧪 Works in niimbluelib |
| D101 | 24 mm | 🧪 Works in niimbluelib |
| N1 | 12 mm | 🧪 Works in niimbluelib |
| B1, B1 Pro, B21 Pro, B21-C2B, M2_H | 48 mm | 🧪 Works in niimbluelib |
| B3S_P | 72 mm | 🧪 Works in niimbluelib |
| B4 | 104 mm | 🧪 Works in niimbluelib |
| D11S, D11 Pro, H1S | 12 mm | 📄 From the protocol notes only |
| B21, B21S, B21S-C2B, B21-L2B | 48 mm | 📄 From the protocol notes only |

Only the D11 has been tried with Sticker Bench on a real printer. 🧪 means people have reported that model [printing with niimbluelib](https://github.com/MultiMote/niimbluelib/issues/1), the open-source library this app takes its protocol from.

**Have one of these?** Please print a label and [report how it went](../../issues/new?template=printer-report.yml).

> [!WARNING]
> Some D110_M printers with old firmware have been reported to stop working for good after printing from other apps. Update yours to 4.23 or later in NIIMBOT's phone app first. Sticker Bench warns you if it's older.

## 🔄 Updates and firmware

When there's a newer Sticker Bench, a button appears next to the version number. It opens the download page.

When there's newer firmware for your printer, the app tells you, but it doesn't install it. The wrong file can permanently disable a printer, so use NIIMBOT's phone app for that. Point at the printer's name to see its model and firmware.

## 🔒 Privacy

Labels, pictures and spreadsheets stay on your computer. The app goes online for three things:

| What for | Where | What it sends |
|---|---|---|
| The size of a roll it doesn't know | NIIMBOT | The roll's product code |
| Newer firmware | NIIMBOT | The printer's model and firmware version |
| A newer Sticker Bench | GitHub | Nothing about you or your printer |

To turn off both update checks, click the version number and untick the box at the bottom.

## 🔎 How it works

```mermaid
flowchart TD
    R[Chip in the roll] -- label size --> A[Label design]
    B[Excel or CSV row] -- text and codes --> A
    A --> C[Exact dots]
    C --> P[Preview on screen]
    C -- Bluetooth LE --> E[NIIMBOT printer]
```

The preview and the printer get the same dots, so what you see is what prints.

## 🔧 Development

For the Windows app, you need Windows and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
dotnet run --project src     # run the app
dotnet test tests            # run the tests, including a simulated printer
```

| Folder | What's in it |
|---|---|
| `src/Printer` | Protocol, print sequences, Bluetooth LE |
| `src/Labels` | Label file, drawing, editor canvas, spreadsheets, roll list |
| `tests` | Tests and the simulated printer |
| `mac` | The Mac app and its tests |

### On a Mac

The Mac app shares the protocol, label files, spreadsheets and tests with the Windows app, and has its own window (Avalonia), drawing and Bluetooth in `mac`. You need macOS 14 or later, Xcode and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```sh
mac/build.sh            # makes dist/Sticker Bench.app, or add x64 for Intel Macs
dotnet test mac/tests   # the shared tests, plus the Mac window with a simulated printer
```

- Open the built app rather than using `dotnet run`: macOS only allows Bluetooth in an app that says why it needs it.
- The app is signed only for this Mac unless you set `SIGN_AS` to an Apple "Developer ID Application" certificate, so macOS may ask about Bluetooth again after each build, and other people have to allow it under **System Settings > Privacy & Security**.
- To have Apple check (notarize) a signed build, save a login once with `xcrun notarytool store-credentials`, then set `NOTARY_PROFILE` to the name you gave it.
- Changes to `src/Printer` or the shared files in `src/Labels` reach both apps. Changes to the window, canvas or drawing need making in both.

<details>
<summary><b>Making a release</b></summary>

1. Raise `<Version>` in `src/StickerBench.csproj` and add an entry at the top of [CHANGELOG.md](CHANGELOG.md). A test checks that they match, and the app shows the changelog when you click its version number.
2. On Windows, build the single-file app:

   ```powershell
   dotnet publish src -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
   ```

3. On a Mac, with `SIGN_AS` and `NOTARY_PROFILE` set as above, run `mac/build.sh` and then `mac/build.sh x64`. Each makes a zip in `dist`.
4. Commit, tag the commit `v` + version, push both, and create a GitHub release with `StickerBench.exe` and both Mac zips attached. Attach all three before publishing, because both apps tell people about the newest release.

</details>

<details>
<summary><b>Notes on the D11</b></summary>

- It uses protocol 1 and has a 96-dot print head.
- The roll chip's capacity is 6/5 of the real label count.
- The printer has no known signal for its charger. The app works it out from jumps in the battery voltage, so it only knows once it has seen the charger connected or removed.
- Looked-up rolls are kept in `%APPDATA%\Sticker Bench\rolls.json`, or `~/Library/Application Support/Sticker Bench/rolls.json` on a Mac.

</details>

## 🙌 Credits

Protocol details come from [niimbluelib](https://github.com/MultiMote/niimbluelib) (MIT) and the [NIIMBOT Community Wiki](https://printers.niim.blue/). Codes are drawn with [ZXing.Net](https://github.com/micjahn/ZXing.Net), and spreadsheets are read with [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader).

## 📄 License

Sticker Bench is released under the [MIT license](LICENSE). You can use, change and share it as long as you keep the copyright notice. The libraries it uses keep their own licenses.

<sub>Sticker Bench is an independent project and isn't affiliated with NIIMBOT.</sub>
