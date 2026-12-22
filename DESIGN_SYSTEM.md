# Desktop Office Design System (Anti-AI-Slop Specification)

**Target Stack:** `.NET 10` (`net10.0-windows`) · `Avalonia UI 12.1.6` (Skia) · `Avalonia.Themes.Fluent`  
**Design Lineage:** Microsoft Word (Office 365 / Fluent Desktop) & LibreOffice Writer (Tabbed / Classic Breeze)  
**Replaces:** Legacy `DESIGN.md` ("Linear / Figma-inspired" dark-mode web-app theme)

---

## 1. Core Mandate: Eliminating AI-Slop Aesthetics

This application is a **native Windows document processor and multi-format office suite**, not a dark-mode developer SaaS tool. Every visual decision must prioritize **long-form reading comfort, spatial predictability, high information density without clutter, and tactile desktop familiarity**.

### Strictly Banned Anti-Patterns (Zero Tolerance)
1. **No "Linear / Figma / SaaS" Aesthetic:** Do not default to dark obsidian backgrounds (`#0D0F12`), floating bottom pill docks, recessed `Ctrl+K` hero search bars in the title bar, or glowing neon accents.
2. **No Tailwind Developer Palette:** Remove neon format badges (`#EF4444`, `#10B981`, `#A855F7`, `#14B8A6`) and IDE themes (`Tokyo Night`, `Monokai Dimmed`, `Midnight Nord`) as primary themes.
3. **No Developer Fonts in UI Chrome:** Never use `Inter` or `JetBrains Mono` as the primary desktop chrome font. Windows users expect native `Segoe UI Variable` (falling back to `Segoe UI`). Reserve monospace strictly for plain-text/code editors (`AvaloniaEdit`), XML/JSON views, and optional numeric alignment.
4. **No Floating Tool Docks Over Document Paper:** Tools belong in docked top chrome (Ribbon / Classic Toolbars) and a docked bottom Status Bar. Nothing should ever float over the bottom of the user's document page.
5. **No Rounded Web-App Pills (`CornerRadius="10"`):** Desktop office controls use crisp, restrained geometry: `2px`–`4px` for toolbar buttons, inputs, and tabs; `6px` max for dialogs and popovers; `0px` for docked panes, rulers, and document paper sheets.
6. **No Bouncy / Gimmicky Micro-Animations:** Remove `scale(0.98)` press-shrink animations and slow `160ms` slide-in sidebars. Desktop office UI must feel **instantaneous**: `0ms` for menus/tabs/tool toggles, `70ms` linear fade max for hover fills.
7. **No Fake CSS-Style Formatting Hacks:** Never simulate text underlines with `<Border Height="1.5" />` or render a Word document as a vertical stack of bordered `<TextBox>` cards.
8. **No Emoji or Unaligned Icons:** Every command icon must use crisp vector `StreamGeometry` (`16x16` standard, `24x24` or `32x32` large Ribbon split buttons) aligned to the pixel grid (`UseLayoutRounding="True"`).

---

## 2. Color System & Theme Presets

### Default Theme: `Office Light` (Default on First Launch)
Real document editors open in **Light Mode** so the white document page sits naturally on a calm, cool-neutral desk without harsh luminance shock.

| Semantic Token Key | Role | Office Light (Default) | Office Classic Gray | Office Dark Gray |
| :--- | :--- | :--- | :--- | :--- |
| `AppChromeBackgroundBrush` | Title bar, QAT, inactive tab strip | `#F3F3F3` | `#E6E6E6` | `#202020` |
| `RibbonSurfaceBrush` | Active ribbon band, docked toolbars, active tab | `#FFFFFF` | `#F5F6F7` | `#2B2B2B` |
| `DeskCanvasBackgroundBrush` | Workspace backdrop behind document pages | `#E8EAED` | `#D8DCE2` | `#1A1A1A` |
| `PaperSurfaceBrush` | Document page sheet (always white unless dark-paper mode) | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` |
| `PanelSurfaceBrush` | Left Navigation Pane, Right Properties Pane | `#F7F7F7` | `#EFEFEF` | `#252525` |
| `StatusBarBackgroundBrush` | Bottom docked status bar (`24px`) | `#F3F3F3` | `#E6E6E6` | `#202020` |
| `RulerBackgroundBrush` | Horizontal & vertical page ruler track | `#F3F3F3` | `#EAEAEA` | `#262626` |
| `RulerActiveMarginBrush` | Printable text area on ruler | `#FFFFFF` | `#FFFFFF` | `#333333` |
| `HairlineBorderBrush` | `1px` panel dividers, ribbon bottom border, group separators | `#D6D6D6` | `#C8C8C8` | `#3A3A3A` |
| `InputBorderBrush` | Text boxes, combo boxes, spin buttons | `#B8B8B8` | `#A8A8A8` | `#4D4D4D` |
| `TextPrimaryBrush` | Menu labels, ribbon labels, dialog headers | `#1F1F1F` | `#1A1A1A` | `#F2F2F2` |
| `TextSecondaryBrush` | Group captions, status bar metadata, inactive tabs | `#5C5C5C` | `#525252` | `#A8A8A8` |
| `TextDisabledBrush` | Disabled commands and unavailable inputs | `#A0A0A0` | `#949494` | `#666666` |
| `ControlHoverBrush` | Toolbar button / menu item hover fill | `#E5E5E5` | `#DCDCDC` | `#383838` |
| `ControlPressedBrush` | Toolbar button pressed fill | `#D4D4D4` | `#CCCCCC` | `#444444` |
| `ControlCheckedBrush` | Toggled-on formatting buttons (Bold, Italic, Align) | `#CFE0F5` | `#C7DCF4` | `#1F3B5C` |
| `ControlCheckedBorderBrush` | `1px` border on toggled-on buttons | `#8AB4E8` | `#7BA9E2` | `#3B6EA5` |
| `AccentBrush` | Active ribbon tab underline, primary dialog button, focus ring | `#185ABD` | `#185ABD` | `#4C8EE0` |
| `AccentHoverBrush` | Primary dialog button hover | `#144BA0` | `#144BA0` | `#629EE8` |
| `AccentTextBrush` | Text on solid `AccentBrush` | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` |
| `PaperShadowBrush` | Subtle realistic paper elevation | `0 2 8 0 #22000000` | `0 2 8 0 #26000000` | `0 4 14 0 #66000000` |
| `WarningBannerBrush` | Non-intrusive info/recovery bar (like Word's yellow message bar) | `#FFF4CE` | `#FFF4CE` | `#433519` |
| `DangerBrush` | Destructive actions, spellcheck squiggles | `#C42B1C` | `#C42B1C` | `#F1707A` |

### Restrained Format Identity Colors (Glyphs & Small Accents Only)
Use format colors **only** for the `16x16` file-type icon on document tabs and Backstage recent files—never as loud neon pill backgrounds:
- **Word / Rich Text (`.docx`, `.odt`, `.rtf`):** `#185ABD` (Document Blue)
- **PDF (`.pdf`):** `#B72B2B` (Editorial Crimson)
- **Spreadsheet (`.xlsx`, `.ods`, `.csv`, `.tsv`):** `#107C41` (Spreadsheet Green)
- **Presentation (`.pptx`):** `#B7472A` (Slide Terracotta)
- **Markdown / Code / Text (`.md`, `.txt`, `.json`, `.xml`):** `#5B5FC7` (Slate Indigo)
- **Images & eBooks (`.png`, `.jpg`, `.svg`, `.epub`):** `#0F766E` (Muted Teal)

---

## 3. Typography System (`Themes/Typography.axaml`)

Replace `Inter` as the UI font with native Windows typography:

```xml
<FontFamily x:Key="UiFont">Segoe UI Variable Text, Segoe UI, Arial</FontFamily>
<FontFamily x:Key="UiDisplayFont">Segoe UI Variable Display, Segoe UI, Arial</FontFamily>
<FontFamily x:Key="MonoFont">Cascadia Mono, Consolas, Courier New</FontFamily>
<FontFamily x:Key="DefaultDocFont">Calibri, Aptos, Segoe UI, Arial</FontFamily>
```

| Style Class | Font | Size | Weight | Line Height | Usage |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `office-tab` | `UiFont` | `12px` | `Normal` (`SemiBold` when active) | `16px` | Ribbon tabs (`Home`, `Insert`, `Layout`) and document tabs |
| `office-label` | `UiFont` | `12px` | `Normal` | `16px` | Ribbon button labels, menu items, inspector labels |
| `office-group-caption` | `UiFont` | `11px` | `Normal` | `14px` | Bottom-centered Ribbon group titles (`Clipboard`, `Font`, `Paragraph`) |
| `office-status` | `UiFont` | `11.5px` | `Normal` | `16px` | Bottom status bar readouts (`Page 1 of 4`, `1,240 words`, `100%`) |
| `office-dialog-title` | `UiDisplayFont` | `16px` | `SemiBold` | `22px` | Modal titles, Backstage section headers |
| `office-section-title` | `UiFont` | `13px` | `SemiBold` | `18px` | Navigation pane headers, inspector collapsible sections |

---

## 4. Application Shell & Window Layout

Replace the current 3-row browser-style shell in `MainWindow.axaml` with a **6-zone Desktop Office Shell**:

```text
┌──────────────────────────────────────────────────────────────────────────────┐
│ [App Icon] [Save][Undo][Redo][Print] | Document1.docx - Saved | [-][□][×]    │ <- Row 0: Title Bar + QAT (32px)
├──────────────────────────────────────────────────────────────────────────────┤
│ [File]  Home   Insert   Layout   Review   View   | [PDF Tools]   [Compact ^] │ <- Row 1: Ribbon Tab Strip (28px)
├──────────────────────────────────────────────────────────────────────────────┤
│  Paste | Calibri ▼ 11 ▼ | B I U S | ≡ ≡ ≡ ≡ | Heading 1 | Heading 2 | Find   │ <- Row 2: Active Ribbon Band (88px)
│  Cut   | A+ A-  A▼  🖍  | •  1.   | ↕  → ←  | Normal    | Subtitle  | Replace│    (or 36px in Compact/Classic mode)
│  Clip. |      Font      |    Paragraph      |         Styles        | Editing│
├──────────────────────────────────────────────────────────────────────────────┤
│ [Doc1.docx ×] [Budget.xlsx ×] [Spec.pdf ×] [+]                               │ <- Row 3: Document Tab Strip (28px, auto-hidden when 1 doc optional)
├───────────────┬──────────────────────────────────────────────┬───────────────┤
│ Navigation    │  |...1...|...2...|...3...|...4...|...5...|   │ Format /      │ <- Row 4: Workspace Grid (*)
│ [Headings]    │ ┌──────────────────────────────────────────┐ │ Properties    │    Left Nav (240px, collapsible)
│ [Pages]       │ │                                          │ │ (260px,       │    Center Desk + Ruler + Paper
│ [Results]     │ │            Document Paper                │ │  collapsed    │    Right Inspector (optional)
│               │ │           (8.5" x 11" / A4)              │ │  by default)  │
├───────────────┴──────────────────────────────────────────────┴───────────────┤
│ Page 1 of 4  |  1,248 words  |  English (US)  | DOCX  | [Read][Print] -══+100%│ <- Row 5: Docked Status Bar (24px)
└──────────────────────────────────────────────────────────────────────────────┘
```

### Zone-by-Zone Specifications

#### Row 0 — Title Bar & Quick Access Toolbar (`32px`)
- **Left (Quick Access Toolbar):** `24x24` icon-only buttons with `2px` spacing: `Save` (`Ctrl+S`), `Undo` (`Ctrl+Z`), `Redo` (`Ctrl+Y`), `Print` (`Ctrl+P`), and a small `▾` QAT customize chevron.
- **Center:** Centered document title (`Document1.docx`) + subtle muted save-state indicator (`— Unsaved` or `— Read-Only`). No oversized search pill here.
- **Right:** Standard Windows caption buttons (`Minimize`, `Maximize/Restore`, `Close` — `46px` wide each, red `#C42B1C` hover on Close, matching native Win11 chrome).

#### Row 1 & Row 2 — Command Bar (Dual UI Mode: Tabbed Ribbon & Classic Menu/Toolbar)
Just like **LibreOffice Writer's User Interface Picker**, support two clean command layouts toggled via a small chevron on the right edge of the tab strip (persisted in `UserAppSettings`):
1. **Tabbed Ribbon (Default, Microsoft Word style):**
   - `File` button on the far left styled in `AccentBrush` (opens full-window **Backstage View**).
   - Core static tabs: `Home`, `Insert`, `Layout`, `Review`, `View`.
   - **Contextual Tabs** (appear on the right with a subtle top accent line only when relevant):
     - `PDF Tools` (when a `.pdf` tab is active: Annotate, Redact, Sign, Organize Pages, Protect)
     - `Spreadsheet` / `Formulas` (when `.xlsx`/`.ods`/`.csv` is active)
     - `Table Design` (when cursor is inside a `.docx`/`.odt` table)
     - `Image Tools` (when an image tab or inline image is selected)
     - `Markdown / Code` (when `.md`/code is active: Split Preview, Syntax, Wrap)
   - Inside the `88px` Ribbon band, organize commands into **vertical groups** separated by `1px` `HairlineBorderBrush` dividers (`Margin="6,6"`), each with a `11px` muted group caption anchored at the bottom (`Clipboard`, `Font`, `Paragraph`, `Styles`, `Editing`).
   - Support **Single-Line Compact Ribbon (`38px`)** toggle for smaller screens.
2. **Classic Menu Bar + Standard/Formatting Toolbars (LibreOffice Writer classic mode):**
   - Native `<Menu>` bar (`File`, `Edit`, `View`, `Insert`, `Format`, `Tools`, `Window`, `Help`) (`24px`)
   - Single-row Standard + Formatting Toolbar (`32px`) directly beneath it.

#### Row 3 — Document Tab Bar (`28px`)
- Crisp flat tabs (`CornerRadius="3,3,0,0"`) sitting cleanly above the workspace, **not** crammed into the Windows title bar.
- Each tab shows: `14x14` format icon, filename (`MaxWidth="180"`, `TextTrimming="CharacterEllipsis"`), tiny `*` or dot when dirty, and `16x16` close `×` button.
- Right-click context menu: `Save`, `Close`, `Close Others`, `Close Tabs to the Right`, `Pin Tab`, `Copy Full Path`, `Open Containing Folder`.

#### Row 4 — Workspace Area (`*`)
- **Left Navigation Pane (`240px`, resizable `180px–360px`, collapsible):**
  - Mode-aware tabs:
    - For `.docx`/`.odt`/`.md`: `Headings` (live document outline tree), `Pages` (page thumbnails), `Results` (search hits).
    - For `.pdf`: `Pages` (drag-and-drop thumbnails), `Outline` (PDF bookmarks), `Annotations`.
    - For `.xlsx`/`.ods`: `Sheets` & `Named Ranges`.
- **Center Document Desk:**
  - `DeskCanvasBackgroundBrush` (`#E8EAED` in Light Mode).
  - Optional **Horizontal Ruler (`22px`)** and **Vertical Ruler (`22px`)** docked to the top and left of the scroll viewport for paged document formats (`.docx`, `.odt`, `.rtf`). Shows inch/cm tick marks, shaded non-printable margins, and draggable first-line/hanging indent triangles.
  - Crisp white paper sheet(s) centered with `1px` `#C6C6C6` border and `PaperShadowBrush`.
- **Right Contextual Inspector (`260px`, collapsed by default):**
  - Opens on demand (e.g., Page Setup details, PDF Inspector/Security, Image Adjustments, Document Properties). Never steals horizontal space by default.

#### Row 5 — Docked Status Bar (`24px`)
Full-width docked bar at the very bottom of `MainWindow` with `1px` top border (`HairlineBorderBrush`):
- **Left Cluster:**
  - Clickable `Page 1 of 12` (opens Go To Page popover)
  - Clickable `1,248 words` (opens Word/Character/Paragraph Count dialog)
  - Spellcheck / Language indicator (`English (US)` with subtle check or error count)
  - Format & Encoding tag (`DOCX` / `UTF-8` / `PDF 1.7`)
- **Right Cluster:**
  - View Mode segmented icon buttons (`Read Mode`, `Print Layout`, `Web Layout` — or `Editor / Split / Preview` for Markdown)
  - Continuous **Zoom Slider** (`25%` to `400%`, `110px` wide) with `-` and `+` step buttons and clickable `100%` readout (opens Zoom dialog / Fit Width / Fit Page).

---

## 5. Backstage View (`File` Tab) & Start Experience

Clicking the accent-colored `File` tab opens a full-window **Backstage View** (just like Microsoft Word):
- **Left Rail (`200px`, `AccentBrush` or deep neutral `#1B3A6B`):**
  - `← Back` button (`Esc` returns immediately to document)
  - `Home` (Quick Templates + Recent Files table with Pin/Remove)
  - `New` (Blank Document, Blank Spreadsheet, Blank Markdown, Blank PDF, plus built-in templates: Business Letter, Report, Meeting Notes, Invoice)
  - `Open` (Browse local files, Recent Folders)
  - `Info` (Document Metadata: Title, Author, Subject, File Size, Word Count, Permissions/Password Protection, Inspect/Sanitize)
  - `Save` / `Save As` (Format picker: `.docx`, `.odt`, `.rtf`, `.pdf`, `.md`, `.html`, `.txt`)
  - `Print` (Integrated Print Settings + Live Page Preview canvas!)
  - `Export` (Export to PDF, Export Pages as Images, Convert Format)
  - `Options` (UI Mode: Ribbon vs. Classic, Theme, Units: Inches/cm, Default Font, Auto-Save interval, Spellcheck language)

---

## 6. Control Styling & Interaction Standards

1. **Ribbon Split Buttons & Dropdowns:**
   - Standard small button: `24px` height, `CornerRadius="3"`, `Padding="6,0"`.
   - Large Ribbon button (e.g., `Paste`, `Insert Table`, `Export PDF`): `32x32` icon stacked above 2-line `11px` label, total height `66px`, `MinWidth="46px"`.
   - Active/toggled state (`Bold`, `Italic`, `Align Left`, `Highlight`): solid `ControlCheckedBrush` background + `1px` `ControlCheckedBorderBrush` border. Never use glowing drop shadows or bright accent fills for formatting toggles.
2. **Tooltips with Keyboard Shortcuts:**
   - Every toolbar/ribbon button must show a structured tooltip: **Bold Command Name (`Ctrl+B`)** on line 1, and a 1-sentence plain-English description on line 2.
3. **Keyboard-First Navigation:**
   - Support standard Office accelerators: `Ctrl+N`, `Ctrl+O`, `Ctrl+S`, `F12` (Save As), `Ctrl+P` (Print), `Ctrl+F` (Find), `Ctrl+H` (Replace), `Ctrl+G` (Go To), `Ctrl+B/I/U`, `Ctrl+L/E/R/J` (Align), `Ctrl+[/]` (Font size), `Ctrl+Shift+L` (Bullets), `Alt` KeyTips for Ribbon/Menu access.
4. **DPI & Pixel Crispness:**
   - Set `UseLayoutRounding="True"` on `MainWindow` and every UserControl.
   - Verify clean rendering at `100%`, `125%`, `150%`, and `200%` Windows scaling with zero blurry borders or clipped text.
