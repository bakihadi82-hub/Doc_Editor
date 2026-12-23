# Shippable Software Roadmap & Release Checklist

**Goal:** Turn `PdfStudio.slnx` from a multi-format prototype into a complete, stable, installable, daily-driver Windows desktop office application.  
**Execution Rule:** Complete phases strictly in order. Every phase must end with `dotnet build PdfStudio.slnx` (0 errors) and `dotnet test PdfStudio.slnx` (100% pass) before starting the next phase.

---

## Phase 0 — Foundation & Monolith Decomposition

**Objective:** Make the codebase modular and safe to iterate on without breaking existing passing tests.

1. **Workspace Abstraction:**
   - Add `IDocumentWorkspace`, `WorkspaceCapabilities`, `StatusBarSnapshot`, and `IPrintableDocument` in `PdfStudio.Core/Documents/`.
   - Refactor `PdfWorkspaceViewModel`, `RichDocWorkspaceViewModel`, `SpreadsheetWorkspaceViewModel`, `MarkdownTextWorkspaceViewModel`, and `ImageWorkspaceViewModel` to implement `IDocumentWorkspace`.
2. **Decompose `MainWindow.axaml` (2,195 lines) & `MainWindowViewModel`:**
   - Extract all modal overlays (Signature, Password, Unsaved Changes, Error, New Tab, Find/Replace) into `src/PdfStudio.App/Views/Dialogs/`.
   - Extract shell chrome into `src/PdfStudio.App/Views/Shell/` (`TitleBarView`, `DocumentTabStripView`, `NavigationPaneView`, `StatusBarView`).
   - Enforce a hard file-size guideline: no new XAML view or C# class over ~400 lines.
3. **Format Registry:**
   - Replace hardcoded `switch` blocks in `MainWindowViewModel.MultiFormat.cs` with an `IDocumentFormatRegistry` registered via `Microsoft.Extensions.DependencyInjection`.
4. **Acceptance Criteria:** All existing tests in `tests/PdfStudio.Tests/` pass unchanged (or updated cleanly for extracted dialog/shell paths).

---

## Phase 1 — Material 3 Expressive Desktop Shell

**Objective:** Ship a cohesive, mouse-first multi-format desktop shell built around **Material 3 Expressive** tokens, tonal surfaces, iconography, and spring motion.

1. **Theme & Typography System:**
   - Implement `Themes/DesignTokens.axaml`, `Themes/Typography.axaml`, `Themes/Controls.axaml`, and `Themes/ThemePreset.cs` with `Expressive Indigo` (default), `Warm Sage`, and `Expressive Dark` using **Plus Jakarta Sans** and **JetBrains Mono**.
   - Bundle official **Material Symbols Rounded** vector paths rendered on an optical 960×960 grid via `Controls/M3/SymbolIcon`.
2. **Build the 6-Zone Shell:**
   - `TitleBarView.axaml` (`40px`): Expressive Save split button, Quick Access Toolbar, centered title + save-state pill, search/theme buttons, and native Windows caption controls.
   - `RibbonBarView.axaml`: Primary pill `File` button + `Home`, `Insert`, `Layout`, `Review`, `View` + tertiary tonal contextual tabs (`PDF Tools`, `Spreadsheet`, `Table Design`, `Image Tools`, `Markdown / Code`, `Slides`) + Compact Ribbon toggle.
   - `ClassicMenuBarView.axaml`: Classic `Menu` (`File Edit View Insert Format Tools Window Help`) + Standard/Formatting toolbars, switchable from `View` or `File → Options`.
   - `DocumentTabStripView.axaml` (`36px`): Rounded active document tab cards with subtle format icons and GPU offset transitions.
   - `NavigationPaneView.axaml` (`56px` collapsed rail / resizable expanded rail): Unified left pane hosting Headings/Outline/Slides, Page Thumbnails, and Search Results.
   - `StatusBarView.axaml` (`32px`): Docked bottom bar with Page X of Y, Word/Char Count, Language/Spellcheck, Format/Encoding, View Mode connected button groups, and continuous M3 Zoom Slider.
3. **Backstage View (`BackstageView.axaml`):**
   - Full-window `File` view with expanded M3 Navigation Rail (`Home`, `New`, `Open`, `Info`, `Save / Save As`, `Print`, `Export`, and `Options`).
4. **Acceptance Criteria:** Headless UI tests verify switching between Ribbon and Classic modes, theme switching (`Expressive Indigo` default), contextual tab activation per file type, and Backstage open/close (`Esc`).

---

## Phase 2 — True Flowing Rich-Text Document Editor

**Objective:** Replace the block-of-`TextBox` `.docx` editor with a real word-processing canvas.

1. **Rich Flow Document Model (`PdfStudio.Core/Documents/Flow/`):**
   - Upgrade `RichDocModel` to support fonts, font sizes, text colors, highlight colors, strikethrough, superscript/subscript, paragraph alignment (`Left`, `Center`, `Right`, `Justify`), line spacing (`1.0`, `1.15`, `1.5`, `2.0`), paragraph before/after spacing, indents, nested lists, inline images, page breaks, headers/footers, and page margins/size.
   - Preserve untouched OpenXML elements on save so complex `.docx` files never lose data.
2. **Paginated Canvas & Selection (`RichDocumentCanvasControl`):**
   - Render true paginated paper sheets (`Letter` / `A4` / `Legal`) using `TextLayout` + Skia.
   - Implement document-wide cursor navigation, cross-paragraph mouse & keyboard selection, double-click word / triple-click paragraph selection, Windows IME input, and rich HTML/RTF/Plain-Text clipboard copy & paste.
   - Wire all `Home` and `Layout` Ribbon controls (Font Family, Font Size, Grow/Shrink Font, Bold/Italic/Underline/Strike, Text Color, Highlight, Alignment, Spacing, Lists, Styles Gallery, Margins, Orientation, Page Size).
3. **Interactive Page Rulers (`PageRulerControl`):**
   - Add horizontal and vertical rulers synced to document margins and active paragraph indents (toggleable in `View → Ruler`).
4. **Offline Spellcheck (`WeCantSpell.Hunspell`):**
   - Bundle `en_US` (and `en_GB`/`en_CA`) Hunspell dictionaries as embedded/content assets.
   - Render crisp red wavy underlines under misspelled words, right-click context menu with top 5 suggestions + `Add to Dictionary` + `Ignore All`, and `Review → Spelling` dialog.
5. **Acceptance Criteria:** Automated round-trip tests prove `.docx` open → mixed inline edit → table edit → image insert → save → reopen preserves formatting, styles, and untouched XML parts.

---

## Phase 3 — Native Multi-Format Expansion & Spreadsheet Upgrade

**Objective:** Deliver genuine native reading/editing across all common office and document formats.

1. **OpenDocument & RTF Native Support:**
   - Implement `OdtDocumentService` (`.odt` read/write into `FlowDocument`).
   - Implement `RtfDocumentService` (`.rtf` read/write into `FlowDocument`).
   - Implement `OdsSpreadsheetService` (`.ods` read/write into `SpreadsheetWorkbookData`).
2. **Spreadsheet Editor Upgrade (`SpreadsheetEditorView`):**
   - Add an Excel-style **Formula Bar** (`[A1] [fx] [=SUM(B2:B10)]`) above the grid.
   - Implement a lightweight deterministic formula engine supporting arithmetic, ranges (`A1:B10`), and core functions (`SUM`, `AVERAGE`, `COUNT`, `MIN`, `MAX`, `IF`, `ROUND`, `CONCAT`, `LEN`, `VLOOKUP`).
   - Support cell formatting (bold, italic, alignment, number/currency/percentage formats, fill/font color), freeze top row, and multi-cell TSV copy/paste.
3. **Additional Native Viewers & Formats:**
   - **`.pptx` Viewer:** Read OpenXML slides into a Skia-rendered slide canvas with left slide-thumbnail rail, speaker notes, and Export to PDF.
   - **`.epub` Reader:** Parse EPUB 2/3 container/OPF/TOC/XHTML into the `FlowDocument` reader with chapter navigation in the Left Navigation Pane.
   - **Images (`.svg`, `.gif`, `.tiff`):** Add `Svg.Skia` for vector SVGs, animated GIF playback/frame stepping, and multi-page TIFF page switcher.
   - **HTML / Code / Config:** Add `.html`/`.htm` live split preview, `.yaml`/`.yml`/`.toml`/`.ini`/code syntax highlighting in `AvaloniaEdit`, and JSON/XML formatters.
   - **Legacy `.doc` / `.xls` Handling:** Detect OLE2 binary headers cleanly and show a helpful conversion/preview banner instead of failing with a generic error.
4. **Unified `IExportService`:**
   - Implement Export to PDF for `FlowDocument`, `SpreadsheetWorkbookData`, `Markdown`, `PPTX`, and `Images`, plus cross-format conversions (`.docx` ↔ `.odt` ↔ `.rtf` ↔ `.html` ↔ `.md` ↔ `.txt`).
5. **Acceptance Criteria:** Unit tests in `V2MultiFormatAndTextTests` expanded to cover every new format with synthetic fixture files generated in-memory (round-trip read/write + export to PDF verification).

---

## Phase 4 — Desktop Software Essentials

**Objective:** Add the core features users expect from every real desktop document app.

1. **Native Windows Printing & Print Preview:**
   - Implement `WindowsPrintService` rendering `IPrintableDocument` pages at printer DPI (`300`/`600 DPI`) via Skia → Windows Print Spooler (`System.Drawing.Printing` or Win32 `PrintDlgEx` / XPS Print API).
   - Integrate live Print Preview, printer selector, page range (`All`, `Current Page`, `1-3, 5`), orientation, copies, and fit-to-page inside `Backstage → Print` (`Ctrl+P`).
2. **Auto-Save & Crash Recovery:**
   - Periodically snapshot dirty tabs (default every `60s`, configurable in `Options`) to `%LocalAppData%\<AppName>\Recovery\<session-id>\`.
   - Clean up recovery files on normal tab close or save.
   - On startup after an unclean exit, show a non-intrusive Word-style **Document Recovery** banner/pane allowing the user to restore or discard recovered drafts.
3. **Global Find, Replace & Go To (`Ctrl+F`, `Ctrl+H`, `Ctrl+G`):**
   - Unify Find/Replace across all workspaces (match case, whole word, regex toggle for code/text, match counter, live highlight, results list in Navigation Pane).
4. **Window State, MRU & Drag-and-Drop Polish:**
   - Persist multi-monitor-safe window bounds (validate against active screens on restore so the window never opens off-screen).
   - Support dragging files onto the window, dragging tabs to reorder, and opening multiple files from CLI arguments via `SingleInstanceCoordinator`.
   - Prompt gracefully on app exit when multiple tabs have unsaved changes ("Save All / Review / Don't Save / Cancel").

---

## Phase 5 — Packaging, OS Integration & Shipping

**Objective:** Make the app installable, updatable, and distributable like commercial Windows software.

1. **Release Build Profile (`PdfStudio.App.csproj`):**
   - Configure `win-x64` and `win-arm64` release profiles with `PublishReadyToRun=true`, clean version metadata (`AssemblyVersion`, `FileVersion`, `InformationalVersion`), and verified bundling of native `pdfium.dll` + Hunspell dictionaries.
2. **Windows Installer (Inno Setup or WiX v4 MSI):**
   - Add `/installer/setup.iss` (Inno Setup) producing a signed-ready `Setup.exe` with:
     - Per-user (no UAC required) or per-machine install mode.
     - Start Menu shortcut, optional Desktop shortcut, and clean Add/Remove Programs uninstaller.
     - **Windows File Associations** (opt-in checkboxes during install) for `.pdf`, `.docx`, `.odt`, `.rtf`, `.xlsx`, `.ods`, `.csv`, `.md` via `HKCU\Software\Classes` + `Default Programs` registration (`RegisteredApplications`) so Windows "Open with" and Default Apps work properly.
3. **Auto-Updater (`Velopack`):**
   - Integrate `Velopack` (`VelopackApp.Build().Run()` in `Program.cs`) for silent background delta updates from GitHub Releases, plus a manual `Help / Options → Check for Updates` button.
4. **CI/CD Pipeline (`.github/workflows/release.yml`):**
   - On push/PR: `dotnet build` + `dotnet test` on `windows-latest`.
   - On version tag (`v*.*.*`): Build release binaries, package Inno Setup installer + portable `.zip` + Velopack update nupkg, generate SHA-256 checksums, and publish a GitHub Release.
5. **Pre-Ship QA Sign-Off Checklist:**
   - [ ] Cold start to interactive window in `< 1.0s` on mid-range Windows 11 laptop.
   - [ ] Zero unhandled exceptions opening corrupted, password-protected, zero-byte, and read-only files.
   - [ ] Clean DPI rendering at `100%`, `125%`, `150%`, and `200%` scaling.
   - [ ] Full keyboard-only accessibility pass (`Tab`, `Alt` menus, `Ctrl+S/P/F/H/Z/Y/W/Tab`).
   - [ ] Clean install, file-association double-click from Explorer, print to "Microsoft Print to PDF", and clean uninstall leaving zero orphaned registry keys.
