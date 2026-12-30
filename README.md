# Sticker Bench

Windows app for designing labels and printing them on a NIIMBOT D11 over Bluetooth. No NIIMBOT account or phone needed.

Run `dist\StickerBench.exe`. It finds the printer by itself; pairing in Windows isn't required. A printer that's connected to the phone app can't be found.

- Text that sizes itself to its box, QR codes, Code 128 barcodes and pictures
- Buttons that align an item to the left, center, right, top, middle or bottom of the label, circle or side it's on
- The preview shows the exact dots that will print
- Recognizes the loaded roll and sets the label size, including folding cable labels, folding tags, jewelry tags and pairs of round stickers (same design on both sides, or a different one on each)
- Prints one label per row of an Excel or CSV file (see below)
- Copies, darkness, battery level, charger (D11 only) and labels left on the roll
- The version number at the bottom left opens the list of changes ([CHANGELOG.md](CHANGELOG.md))
- Labels save as `.label` files (JSON, pictures included)

The D11 prints the middle 12 mm of a label. Wider labels show the unprinted edges shaded.

## Printing from a spreadsheet

Choose or drop an `.xlsx`, `.xls` or `.csv` file. The first row holds the column names, and the first sheet with rows is used. **Insert a column** puts `{Column}` into the selected text, QR code or barcode. Values appear as Excel shows them. Pick a row to preview it, tick the rows to print, then print. If a run stops partway, the rows that printed are unticked. The label remembers the file and reads it again when it changes. The file stays on this computer.

## Roll detection

The roll's chip holds a product code, not a size. The rolls NIIMBOT lists for the D11 are built in (`src/Labels/d11-rolls.json`, collected 2026-12-29). For any other code, the app looks up the size in NIIMBOT's online catalogue the first time it's seen. Only the product code is sent. Answers are kept in `%APPDATA%\Sticker Bench\rolls.json`, so known rolls work offline. The chip's capacity is 6/5 of the real label count.

## Develop

    dotnet test tests
    dotnet publish src -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist

To release: raise `<Version>` in `src/StickerBench.csproj`, add an entry at the top of `CHANGELOG.md` (a test checks that they match), publish, commit, and tag the commit `v` + version.

- `src/Printer`: protocol, print sequences, Bluetooth LE
- `src/Labels`: label file, drawing, editor canvas
- `tests`: includes a simulated printer

Tested on a D11 (model 512, protocol 1, firmware 9.07, 203 dpi, 96-dot head). D11S, D11_H, D11 Pro, D110 and D110_M are included from the protocol notes but have not been tried on real printers.

Protocol details come from [niimbluelib](https://github.com/MultiMote/niimbluelib) (MIT) and the [NIIMBOT Community Wiki](https://printers.niim.blue/).
