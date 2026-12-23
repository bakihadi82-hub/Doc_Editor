# Architecture & Native Multi-Format Engine Specification

**Codebase:** `PdfStudio.slnx` (`.NET 10` / `net10.0-windows` / `Avalonia 12.1.6`)  
**Goal:** Refactor the current monolithic PDF-first prototype into a modular, maintainable, true multi-format desktop document suite with genuine rich-text editing and broad native file support.

---

## 1. Current Architectural Debt to Fix First

Before adding features or overhauling the UI, the current monoliths must be decomposed so Antigravity and human developers can work safely without breaking bindings:

| Current File | Current Size | Core Problem | Target Refactor |
| :--- | :--- | :--- | :--- |
| `src/PdfStudio.App/Views/MainWindow.axaml` | ~2,195 lines | Title bar, tabs, floating docks, PDF sidebar, inspector, and 8 modals all in one XAML file. | Split into `Shell/TitleBarView.axaml`, `Shell/RibbonBarView.axaml`, `Shell/ClassicMenuBarView.axaml`, `Shell/DocumentTabStripView.axaml`, `Shell/NavigationPaneView.axaml`, `Shell/StatusBarView.axaml`, `Shell/BackstageView.axaml`, and `Views/Dialogs/*.axaml`. |
| `src/PdfStudio.App/ViewModels/MainWindowViewModel*.cs` | ~3,279 lines across 4 files | God-object VM handling PDF annotations, multi-format routing, modals, and tab lifecycle directly. | Introduce `IWorkspaceController` / `IDocumentWorkspace` abstraction. `MainWindowViewModel` owns only shell state (tabs, active workspace, ribbon state, backstage, dialogs). |
| `src/PdfStudio.App/Views/Editors/RichDocEditorView.axaml` | ~296 lines | Renders `.docx` as an `ItemsControl` of separate `<TextBox>` blocks with a fake `<Border>` underline. Cannot select across paragraphs or render mixed inline formatting. | Replace with a real paginated **FlowDocument Canvas** (`RichDocumentCanvasControl`) using Avalonia `TextLayout` / Skia rendering and a unified document model. |
| `src/PdfStudio.Editing.PdfSharp/PdfSharpEditorService.cs` | ~3,088 lines | Monolithic PDF service mixing structural edits, annotations, redaction, forms, and security. | Split into partial classes or dedicated services: `PdfStructuralService`, `PdfAnnotationSerializer`, `PdfRedactionService`, `PdfFormService`, `PdfSecurityService`. |
| `PdfStudio` branding / namespaces | Mixed `PdfStudio` vs `Document Studio` | Assembly, `%LocalAppData%\PdfStudio`, and `README` reflect old PDF-only scope. | Keep internal namespaces stable (or rename cleanly in one dedicated commit) while unifying user-facing product name, window title, installer metadata, and icons. |

---

## 2. Unified Workspace & Format Plugin Architecture

Create a clean abstraction in `PdfStudio.Core/Documents/` so every file format plugs into the Office Shell uniformly without `switch (formatKind)` spaghetti in `MainWindowViewModel`:

```csharp
public interface IDocumentWorkspace : IAsyncDisposable
{
    Guid TabId { get; }
    string FilePath { get; }
    string DisplayName { get; }
    DocumentFormatDescriptor Format { get; }
    bool IsDirty { get; }
    bool IsReadOnly { get; }

    // Unified Shell Integration (binds to Ribbon, Status Bar, Navigation Pane)
    WorkspaceCapabilities Capabilities { get; }
    StatusBarSnapshot StatusSnapshot { get; }   // Page X of Y, Word Count, Encoding, Zoom
    IReadOnlyList<OutlineNode> NavigationOutline { get; }

    // Standard Commands
    Task SaveAsync(string? targetPath = null, CancellationToken ct = default);
    Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default);
    void Undo();
    void Redo();
    void ApplyZoom(double zoomPercent);
    Task<SearchSummary> FindAsync(SearchQuery query, CancellationToken ct = default);
    Task<int> ReplaceAsync(SearchQuery query, string replacement, bool replaceAll, CancellationToken ct = default);
    IPrintableDocument? GetPrintableDocument();
}
```

### `WorkspaceCapabilities` Flags
Controls which Ribbon tabs, buttons, and status bar controls are enabled for the active tab:
- `CanEditText`, `CanFormatRichText`, `CanInsertTables`, `CanInsertImages`, `CanPrint`, `CanExportPdf`, `HasPages`, `HasRulers`, `HasFormulaBar`, `HasPdfTools`, `HasSpellCheck`, `HasSplitPreview`.

---

## 3. Replacing the Broken Rich-Text Editor (`.docx`, `.odt`, `.rtf`)

The single biggest gap between this app and Microsoft Word / LibreOffice Writer is `RichDocEditorView.axaml`. A real word processor **cannot** be built out of an `ItemsControl` of Avalonia `<TextBox>` controls.

### Target Architecture: Paginated Flow Document Engine (`RichDocumentCanvasControl`)

1. **Unified Rich Document DOM (`PdfStudio.Core/Documents/Flow/`)**:
   - Expand `RichDocModel` into a proper tree:
     - `FlowDocument`: `PageSettings` (Size: Letter/A4/Legal, Orientation, Margins in `pt`, Header/Footer sections), `StyleSheet` (Normal, Heading 1–6, Title, Subtitle, Quote, Code), `Sections`.
     - `FlowBlock`: `ParagraphBlock` (alignment, line spacing, space before/after, left/right/first-line indent, list level/marker, shading/border), `TableBlock` (column widths, cell borders, cell shading, merged cells, nested paragraphs), `ImageBlock` (inline/block `SKBitmap` or byte stream, aspect-locked width/height, alt text), `PageBreakBlock`, `HorizontalRuleBlock`.
     - `FlowRun`: `Text`, `FontFamily`, `FontSizePt`, `IsBold`, `IsItalic`, `UnderlineStyle`, `IsStrikethrough`, `IsSuperscript`, `IsSubscript`, `ForegroundHex`, `HighlightHex`, `HyperlinkUri`, plus preserved `OriginalOpenXml` for lossless round-tripping of untouched properties.
2. **Layout & Pagination Engine (`FlowLayoutEngine`)**:
   - Measures each paragraph into wrapped visual lines using Avalonia's `Avalonia.Media.TextFormatting.TextLayout` (which natively supports mixed-style runs, font fallback, ligatures, and bidirectional text via HarfBuzz/Skia).
   - Breaks blocks cleanly across physical pages (`816 x 1056 px` at 96 DPI for US Letter, minus top/bottom margins), respecting `KeepWithNext` on headings and widow/orphan control.
   - Renders each page onto a crisp white sheet with `1px` border and subtle drop shadow, plus live Header/Footer zones and page numbers.
3. **Interactive Editing & Selection (`RichDocumentCanvasControl`)**:
   - Maintain a single document-wide `DocumentPosition(BlockIndex, CharOffset)` and `DocumentSelection(Anchor, Active)` so users can click, drag-select, `Shift+Arrow`, `Ctrl+A`, copy, cut, and paste **across multiple paragraphs, headings, and pages seamlessly**.
   - Implement `ITextInputMethodClient` for full Windows IME support (accents, CJK, emoji picker).
   - Support rich clipboard formats (`CF_HTML` / `CF_RTF` / `CF_UNICODETEXT`) so copy-pasting to/from Microsoft Word, browsers, and LibreOffice preserves bold, italics, headings, lists, and links.
   - **Command-Based Undo/Redo:** Record atomic document transactions (`InsertTextTransaction`, `DeleteRangeTransaction`, `FormatRangeTransaction`, `TableMutationTransaction`) with typing coalescing (grouping consecutive keystrokes within `500ms` or until whitespace/punctuation).
4. **Interactive Horizontal & Vertical Rulers (`PageRulerControl`)**:
   - Synchronized with the active document's `PageSettings.Margins` and the active paragraph's `LeftIndent`, `RightIndent`, and `FirstLineIndent`.
   - Dragging ruler handles updates the active paragraph or page margins live and pushes an undoable transaction.

---

## 4. Complete Native File Format Matrix

Every format listed below must open natively without requiring Microsoft Office or LibreOffice to be installed on the user's machine.

### Tier 1 — Full Native Read, Edit & Save
| Format(s) | Engine / NuGet Package | Native Capabilities Required |
| :--- | :--- | :--- |
| **`.docx`** | `DocumentFormat.OpenXml` (already installed) | Full paragraph/run styles, fonts, sizes, colors, highlights, alignment, line/paragraph spacing, nested bullet/numbered lists, tables (borders, shading, row/col add/delete), inline images, headers/footers, page setup, hyperlinks. Lossless preservation of untouched XML parts (comments, tracked changes, SmartArt). |
| **`.odt`** | Native `System.IO.Compression` + `System.Xml.Linq` (OpenDocument 1.2/1.3 XML) | Parse `content.xml`, `styles.xml`, `meta.xml`, and `Pictures/*` directly into `FlowDocument` and serialize cleanly back to valid `.odt` ZIP packages (`mimetype` stored uncompressed first per ODF spec). |
| **`.rtf`** | Native `RtfParser` / `RtfWriter` in `PdfStudio.Core/Formats/Rtf/` | Full RTF 1.9 tokenizer/parser handling font tables (`\fonttbl`), color tables (`\colortbl`), Unicode escapes (`\uN`), bold/italic/underline, alignment, lists, and simple tables into/from `FlowDocument`. |
| **`.pdf`** | `bblanchon.PDFium.Win32` + `PdfSharpCore` (already installed) | High-DPI Skia rendering, text selection/search, bookmarks, thumbnails, page organize (merge/split/rotate/reorder/extract/delete), annotations, redaction, AcroForms, signatures, encryption, **and native Windows printing**. |
| **`.xlsx`** | `DocumentFormat.OpenXml` (already installed) + formula evaluator (e.g., `NCalc` or custom recursive-descent Excel evaluator) | Multi-sheet editing, **Formula Bar** (`=SUM(A1:A10)`, `AVERAGE`, `COUNT`, `MIN`, `MAX`, `IF`, arithmetic, cell refs), cell styling (bold, italic, alignment, number/currency/percent format, fill/text color), column resizing, freeze header row, TSV clipboard copy/paste. |
| **`.ods`** | Native `System.IO.Compression` + `System.Xml.Linq` | Read/write OpenDocument spreadsheets (`content.xml` `table:table`, `table:table-row`, `table:table-cell`, `office:value-type`, `table:formula`) into the shared `SpreadsheetWorkbookData` model. |
| **`.csv`, `.tsv`** | Existing `SpreadsheetService` (enhance) | Auto-detect delimiter (`,`, `;`, `\t`), UTF-8/UTF-16/Windows-1252 encoding detection, RFC 4180 quoting, large-file streaming/virtualization (100k+ rows without UI freeze). |
| **`.md`, `.txt`, `.html`, `.htm`, `.json`, `.xml`, `.yaml`, `.yml`, `.toml`, `.ini`, `.log`, source code** | `Avalonia.AvaloniaEdit` + `Markdig` (already installed) | Syntax highlighting grammars, line numbers toggle, word wrap toggle, encoding selector (`UTF-8`, `UTF-8 BOM`, `UTF-16`), line-ending selector (`CRLF`/`LF`), live **Split Preview** for `.md` and `.html`, JSON/XML pretty-print & validation. |
| **`.png`, `.jpg`, `.jpeg`, `.webp`, `.bmp`, `.gif`, `.tiff`, `.svg`** | `SkiaSharp` (already installed) + `Svg.Skia` (for `.svg`) | Crisp zoom/pan canvas, EXIF orientation auto-fix, animated GIF frame stepping/playback, multi-page TIFF navigation, non-destructive rotate/flip/crop/resize, format conversion (`Save As`). |

### Tier 2 — Native Read / Viewer + Export to PDF / Text
| Format(s) | Engine / NuGet Package | Native Capabilities Required |
| :--- | :--- | :--- |
| **`.pptx`** | `DocumentFormat.OpenXml` (already installed) + Skia slide renderer | Read slide deck dimensions, slide backgrounds, text boxes, shapes, tables, and embedded images; display slide thumbnail rail + high-DPI Skia slide canvas + speaker notes pane + Export to PDF. |
| **`.epub`** | Native `System.IO.Compression` + `System.Xml.Linq` (EPUB 2/3 OPF/NCX/XHTML) | Parse `META-INF/container.xml`, OPF spine, TOC navigation into Left Navigation Pane, and render chapters in the reflowable `FlowDocument` reader with font-size/margin controls and Export to PDF. |
| **Legacy `.doc` / `.xls`** | Graceful detection (`OLE2` magic bytes `D0 CF 11 E0`) | Never crash or display garbage binary text. Display a clean native info banner explaining legacy binary format support, extract plain text preview if possible, and offer one-click conversion if LibreOffice/Word is detected on the system. |

---

## 5. Unified Cross-Format Export Pipeline (`IExportService`)

Users expect "File → Export" and "File → Save As" to work predictably across formats:

| Source Format | Supported Export Targets |
| :--- | :--- |
| Rich Document (`.docx`, `.odt`, `.rtf`) | `.docx`, `.odt`, `.rtf`, `.pdf` (paginated Skia/PdfSharp export), `.html`, `.md`, `.txt` |
| PDF (`.pdf`) | `.pdf` (flattened / compressed / encrypted), `.png` / `.jpg` (per-page or all pages), `.txt` (extracted text) |
| Spreadsheet (`.xlsx`, `.ods`, `.csv`, `.tsv`) | `.xlsx`, `.ods`, `.csv`, `.tsv`, `.pdf` (paginated table print layout) |
| Markdown / HTML (`.md`, `.html`) | `.md`, `.html`, `.pdf`, `.docx`, `.txt` |
| Presentation (`.pptx`) | `.pdf`, `.png` (slides as images) |
| Image (`.png`, `.jpg`, `.webp`, `.bmp`, `.svg`) | `.png`, `.jpg`, `.webp`, `.bmp`, `.pdf` (embedded on page) |

---

## 6. Performance & Reliability Guardrails

1. **Zero UI-Thread Blocking:** All file I/O, OpenXML/ODF/RTF parsing, PDFium rendering, spellcheck indexing, and exports must run asynchronously off the UI thread with `CancellationToken` support and a subtle status-bar progress indicator.
2. **Large File Resilience:**
   - PDF: Keep the existing prioritized single-thread `PdfiumWorker` + bounded `LruBitmapCache`.
   - Spreadsheets: Virtualize rows and columns; cap eager formula recalculation to visible viewport + dependency graph.
   - Plain Text / Logs: Stream files `> 20 MB` in read-only chunked mode or warn before loading into `AvaloniaEdit`.
3. **Atomic Writes Everywhere:** Retain and enforce the `.tmp` + flush + `File.Move(..., overwrite: true)` pattern across **every** format writer (`.docx`, `.odt`, `.rtf`, `.xlsx`, `.ods`, `.pdf`, `.md`, images) so a power loss or crash can never corrupt an existing user file.
4. **Zero-Copy Memory Hygiene:** Dispose every `SKBitmap`, `SKSurface`, `FileStream`, and `SafePdfHandle` deterministically when tabs close. Add a headless memory/disposal test ensuring opening and closing 20 tabs does not leak native PDFium or Skia handles.
