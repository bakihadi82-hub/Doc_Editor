# Antigravity Agent Instructions & Execution Playbook

Place this file in your repository root (or pass it alongside `DESIGN_SYSTEM.md`, `ARCHITECTURE_AND_FORMATS.md`, and `SHIPPABLE_SOFTWARE_ROADMAP.md` in Antigravity). It enforces strict engineering and UI discipline so the agent builds a real Microsoft Word / LibreOffice Writer-grade desktop app instead of regressing into generic AI-generated UI.

---

## 1. Mandatory Context Reading Order

Before editing any file, read these documents in order:
1. `DESIGN_SYSTEM.md` — Visual rules, banned AI-slop patterns, Office Light/Dark tokens, and 6-zone shell layout.
2. `ARCHITECTURE_AND_FORMATS.md` — Monolith refactor plan, `IDocumentWorkspace` contract, FlowDocument engine, and native format matrix.
3. `SHIPPABLE_SOFTWARE_ROADMAP.md` — Phased execution order and per-phase acceptance gates.

**Important:** Ignore the legacy `DESIGN.md` and `implementation_plan.md` files in the repo root (or delete/archive them in Phase 0); they reflect the old dark-mode Linear/Figma PDF-only prototype.

---

## 2. Non-Negotiable Engineering Guardrails

1. **Work Strictly One Phase (or Sub-Phase) at a Time:** Never attempt to rewrite the entire repository in one pass. Complete one cohesive milestone, run `dotnet build PdfStudio.slnx` and `dotnet test PdfStudio.slnx`, and confirm 0 errors and 100% passing tests before moving on.
2. **Enforce Avalonia 12 Compiled Bindings:** `PdfStudio.App.csproj` sets `<AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>`. Always specify `x:DataType` on every `UserControl`, `Window`, and `DataTemplate`. Never disable compiled bindings to silence errors.
3. **No New Monoliths:** Never create or expand a XAML view or C# class past ~400 lines. Break Ribbon tabs, Backstage pages, Dialogs, and Format Services into focused files.
4. **No Placeholder / Stub Buttons:** Never add a Ribbon button, Menu item, or Backstage option that does nothing, throws `NotImplementedException`, or shows a "Coming soon" toast. Either wire it to real working logic or omit it until its phase.
5. **Preserve Existing Working Features:** Keep all existing PDFium rendering, LRU caching, PDF annotations, redaction, AcroForms, signatures, encryption, atomic saves, and `SingleInstanceCoordinator` working while refactoring the shell around them.
6. **Atomic Saves & Native Disposal:** Every new file writer must write to a `.tmp` file in the target directory and atomically replace via `File.Move(tmp, target, overwrite: true)`. Every `SKBitmap` and native handle must be disposed deterministically.

---

## 3. Pre-Commit "Anti-AI-Slop" UI Self-Audit

Before declaring any UI task finished, verify every item below against your XAML and theme files:
- [ ] Default theme on first launch is **`Office Light`** (`#F3F3F3` chrome, `#FFFFFF` ribbon/paper, `#E8EAED` desk), NOT dark obsidian.
- [ ] UI chrome font is **`Segoe UI Variable Text, Segoe UI`** — zero `Inter` or `JetBrains Mono` on menus, ribbons, tabs, or status bars.
- [ ] Zero floating bottom pill docks hovering over the document canvas.
- [ ] Zero `CornerRadius="10"` pills on desktop toolbars or tabs (max `3–4px` on controls, `0px` on paper sheets and docked panes).
- [ ] Zero `scale(0.98)` press-shrink animations or bouncy transitions.
- [ ] Zero neon Tailwind badge backgrounds (`#EF4444`, `#A855F7`, `#14B8A6`) plastered across tabs or toolbars.
- [ ] Full-width `24px` docked Status Bar at the bottom with real Zoom Slider, View Mode toggles, and live document stats.
- [ ] Both **Tabbed Ribbon** and **Classic Menu + Toolbar** modes work and share the exact same `ICommand` bindings.
- [ ] `UseLayoutRounding="True"` is set on all root views and icons use crisp `16x16` / `24x24` `StreamGeometry`.

---

## 4. Copy-Paste Starter Prompts for Antigravity

Feed these prompts to Antigravity **one at a time**, verifying the running app (`dotnet run --project src\PdfStudio.App`) and test suite (`dotnet test PdfStudio.slnx`) between each prompt.

### Prompt 1 — Phase 0: Decompose the Monolith & Archive Legacy Docs
> Read `ANTIGRAVITY_INSTRUCTIONS.md`, `ARCHITECTURE_AND_FORMATS.md`, and `SHIPPABLE_SOFTWARE_ROADMAP.md`. Execute **Phase 0 only**:
> 1. Archive or remove the outdated `DESIGN.md` and `implementation_plan.md` so they don't conflict with the new specs.
> 2. Introduce `IDocumentWorkspace`, `WorkspaceCapabilities`, `StatusBarSnapshot`, and `IDocumentFormatRegistry` in `PdfStudio.Core`.
> 3. Extract the modal overlays and shell sections out of `MainWindow.axaml` (2,195 lines) into `Views/Dialogs/` and `Views/Shell/` without breaking any existing functionality.
> 4. Run `dotnet build PdfStudio.slnx` and `dotnet test PdfStudio.slnx` and confirm all tests pass.

### Prompt 2 — Phase 1: Office UI Overhaul (Word / LibreOffice Writer Shell)
> Read `DESIGN_SYSTEM.md` and `SHIPPABLE_SOFTWARE_ROADMAP.md` Phase 1. Completely replace the current Linear/Figma dark-mode UI with the authentic Desktop Office shell:
> 1. Replace `DesignTokens.axaml`, `Typography.axaml`, `Controls.axaml`, and `ThemePreset.cs` with `Office Light` (default), `Office Classic Gray`, and `Office Dark Gray` using `Segoe UI Variable` / `Segoe UI`.
> 2. Remove the floating bottom pill dock and the title-bar `Ctrl+K` pill.
> 3. Build the 6-zone shell: `32px` Title Bar + QAT, Tabbed Ribbon (`File`, `Home`, `Insert`, `Layout`, `Review`, `View` + contextual tabs) WITH a toggleable Classic Menu Bar + Toolbar mode, `28px` Document Tab Strip, collapsible Left Navigation Pane, Center Desk, and `24px` docked Bottom Status Bar with Zoom Slider.
> 4. Build the `File` Backstage View (`Home`, `New`, `Open`, `Info`, `Save/Save As`, `Print`, `Export`, `Options`).
> 5. Run the Anti-AI-Slop UI Self-Audit in `ANTIGRAVITY_INSTRUCTIONS.md`, plus `dotnet build` and `dotnet test`.

### Prompt 3 — Phase 2: True Flowing Paginated Rich-Text Editor
> Read `ARCHITECTURE_AND_FORMATS.md` Section 3 and `SHIPPABLE_SOFTWARE_ROADMAP.md` Phase 2. Replace the block-of-`TextBox` `.docx` editor in `RichDocEditorView.axaml`:
> 1. Upgrade `RichDocModel` into a `FlowDocument` tree supporting fonts, sizes, colors, highlights, alignment, line/paragraph spacing, indents, nested lists, inline images, tables, headers/footers, and page margins while preserving untouched OpenXML.
> 2. Build `RichDocumentCanvasControl` using Avalonia `TextLayout` / Skia pagination with true document-wide cross-paragraph selection, caret navigation, IME input, rich HTML/RTF clipboard copy/paste, and coalesced Undo/Redo transactions.
> 3. Add `PageRulerControl` (horizontal & vertical rulers synced to page margins and paragraph indents).
> 4. Integrate offline Hunspell spellchecking (`WeCantSpell.Hunspell`) with red wavy underlines and right-click suggestions.
> 5. Add round-trip `.docx` tests and verify `dotnet test PdfStudio.slnx` passes.

### Prompt 4 — Phase 3: Native Multi-Format Expansion & Spreadsheet Formula Bar
> Read `ARCHITECTURE_AND_FORMATS.md` Sections 4–5 and `SHIPPABLE_SOFTWARE_ROADMAP.md` Phase 3:
> 1. Implement native read/write services for `.odt` (OpenDocument Text), `.rtf` (Rich Text Format), and `.ods` (OpenDocument Spreadsheet).
> 2. Upgrade `SpreadsheetEditorView` with an Excel-style Formula Bar, deterministic formula evaluator (`SUM`, `AVERAGE`, `COUNT`, `MIN`, `MAX`, `IF`, arithmetic, ranges), cell styling, freeze header row, and TSV multi-cell copy/paste.
> 3. Add native viewers for `.pptx` (OpenXML + Skia slides), `.epub` (chapter TOC + FlowDocument reader), `.svg` (`Svg.Skia`), animated `.gif`, multi-page `.tiff`, and `.html` live split preview, plus graceful detection for legacy `.doc`/`.xls`.
> 4. Implement unified `IExportService` (Export to PDF and cross-format conversion).
> 5. Add automated unit tests for every new format and verify `dotnet test PdfStudio.slnx` passes.

### Prompt 5 — Phases 4 & 5: Printing, Crash Recovery, Installer & Shipping
> Read `SHIPPABLE_SOFTWARE_ROADMAP.md` Phases 4 and 5:
> 1. Implement native Windows Printing and live Print Preview inside `Backstage → Print` (`Ctrl+P`) across all `IPrintableDocument` workspaces.
> 2. Implement periodic background Auto-Save to `%LocalAppData%\<AppName>\Recovery\` and a startup Document Recovery banner.
> 3. Unify Find, Replace, and Go To (`Ctrl+F`/`Ctrl+H`/`Ctrl+G`) and multi-tab unsaved-changes exit prompts.
> 4. Add release publish settings (`win-x64`, `PublishReadyToRun`), an Inno Setup installer script (`/installer/setup.iss`) with Windows File Associations, `Velopack` auto-updater integration, and `.github/workflows/release.yml`.
> 5. Run the full test suite and verify the final Pre-Ship QA Checklist.
