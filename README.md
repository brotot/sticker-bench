<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/logo-dark.svg">
  <img src="docs/images/logo-light.svg" alt="Sticker Bench" width="460">
</picture>

**Design labels on your PC and print them on a NIIMBOT D11 over Bluetooth.**<br>
No phone, no account, no driver.

[![Download](https://img.shields.io/badge/Download-Latest_release-1FA5A8?style=flat-square)](../../releases/latest)
[![Changelog](https://img.shields.io/badge/What's_new-Changelog-0E5866?style=flat-square)](CHANGELOG.md)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10_%7C_11-0078D4?style=flat-square)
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
- 🔎 [How it works](#-how-it-works)
- 🔧 [Development](#-development)
- 🙌 [Credits](#-credits)

</details>

## 💡 What is Sticker Bench?

The D11 is a pocket label printer that's meant to be used from a phone. Sticker Bench lets you use it from Windows instead: lay out a label with a mouse and keyboard, see the exact dots that will print, and send it straight to the printer. It reads the chip in the loaded roll, so the label on screen already matches the one in the printer.

<div align="center">
<img src="docs/images/printed.jpg" alt="Three printed labels, each with a QR code, a product name, a size and a price" width="860"><br>
<sub>Three rows of a spreadsheet, printed in one go on a D11.</sub>
</div>

## 🚀 Get started

1. Download `StickerBench.exe` from the [latest release](../../releases/latest). It runs by itself, with nothing to install.
2. Turn the printer on and open the app. It finds the printer without pairing in Windows.
3. Add text, a code or a picture, then press **Print**.

> [!TIP]
> Printer not found? Close the NIIMBOT app on your phone. The printer accepts only one connection at a time.

> [!NOTE]
> The app isn't code-signed, so Windows may show a warning the first time you open it.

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

Plain labels, folding tags and jewelry tags work too, and you can enter a custom size. On labels with two sides, print the same design on both or make each one different.

The D11 prints the middle 12 mm of a label. On wider labels, the preview shades the edges that won't print.

## 📡 Roll detection

The chip in a roll holds a product code, not a size. The rolls found in NIIMBOT's online designs for the D11 are [built in](src/Labels/d11-rolls.json), so those work offline.

For any other roll, the app looks the size up in NIIMBOT's online catalogue the first time it sees it. It sends only the product code, then remembers the answer.

## 🔌 Supported printers

| Printer | Status |
|---|---|
| **D11** | ✅ Tested (model 512, firmware 9.07, 203 dpi) |
| D11S, D11_H, D11 Pro, D110, D110_M | 🧪 Included from the published protocol, not yet tried on a real printer |

## 🔎 How it works

```mermaid
flowchart TD
    R[Chip in the roll] -- label size --> A[Label design]
    B[Excel or CSV row] -- text and codes --> A
    A --> C[Exact dots]
    C --> P[Preview on screen]
    C -- Bluetooth LE --> E[NIIMBOT D11]
```

The preview and the printer get the same dots, so what you see is what prints.

## 🔧 Development

You need Windows and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
dotnet run --project src     # run the app
dotnet test tests            # run the tests, including a simulated printer
```

| Folder | What's in it |
|---|---|
| `src/Printer` | Protocol, print sequences, Bluetooth LE |
| `src/Labels` | Label file, drawing, editor canvas, spreadsheets, roll list |
| `tests` | Tests and the simulated printer |

<details>
<summary><b>Making a release</b></summary>

1. Raise `<Version>` in `src/StickerBench.csproj` and add an entry at the top of [CHANGELOG.md](CHANGELOG.md). A test checks that they match, and the app shows the changelog when you click its version number.
2. Build the single-file app:

   ```powershell
   dotnet publish src -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
   ```

3. Commit, tag the commit `v` + version, push both, and create a GitHub release with `dist\StickerBench.exe` attached.

</details>

<details>
<summary><b>Notes on the D11</b></summary>

- It uses protocol 1 and has a 96-dot print head.
- The roll chip's capacity is 6/5 of the real label count.
- The printer has no known signal for its charger. The app works it out from jumps in the battery voltage, so it only knows once it has seen the charger connected or removed.
- Looked-up rolls are kept in `%APPDATA%\Sticker Bench\rolls.json`.

</details>

## 🙌 Credits

Protocol details come from [niimbluelib](https://github.com/MultiMote/niimbluelib) (MIT) and the [NIIMBOT Community Wiki](https://printers.niim.blue/). Codes are drawn with [ZXing.Net](https://github.com/micjahn/ZXing.Net), and spreadsheets are read with [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader).

<sub>Sticker Bench is an independent project and isn't affiliated with NIIMBOT.</sub>
