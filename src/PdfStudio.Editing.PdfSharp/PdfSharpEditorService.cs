using System.Globalization;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.Content;
using PdfSharpCore.Pdf.Content.Objects;
using PdfSharpCore.Pdf.IO;
using PdfSharpCore.Pdf.Security;
using PdfStudio.Core.Annotations;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Forms;

namespace PdfStudio.Editing.PdfSharp;

/// <summary>
/// Structural and document editing service powered by PdfSharpCore with atomic temp-file replacement.
/// </summary>
public sealed partial class PdfSharpEditorService : IPdfEditorService
{
    public PdfSharpEditorService()
    {
        EncodingBootstrap.EnsureRegistered();
    }

    public Task<PdfMetadataInfo> ReadMetadataAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var doc = PdfReader.Open(filePath, PdfDocumentOpenMode.InformationOnly);
            var info = doc.Info;
            return new PdfMetadataInfo(
                info.Title,
                info.Author,
                info.Subject,
                info.Keywords,
                info.Creator,
                info.Producer);
        }, ct);
    }


    public Task ApplyPlanAndSaveAsync(
        string sourceFilePath,
        string targetFilePath,
        StructuralEditPlan plan,
        PdfMetadataInfo? updatedMetadata = null,
        CancellationToken ct = default,
        PdfSaveOptions? saveOptions = null)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            string tempPath = Path.Combine(
                Path.GetDirectoryName(targetFilePath)!,
                $".{Path.GetFileName(targetFilePath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                using (var input = OpenPdf(sourceFilePath, saveOptions?.SourcePassword, PdfDocumentOpenMode.Import))
                using (var output = new PdfDocument())
                {
                    output.Info.Title = updatedMetadata?.Title ?? input.Info.Title;
                    output.Info.Author = updatedMetadata?.Author ?? input.Info.Author;
                    output.Info.Subject = updatedMetadata?.Subject ?? input.Info.Subject;
                    output.Info.Keywords = updatedMetadata?.Keywords ?? input.Info.Keywords;
                    output.Info.Creator = updatedMetadata?.Creator ?? input.Info.Creator;

                    bool burnRedactions = saveOptions?.BurnRedactions == true;
                    bool flattenForms = saveOptions?.FlattenForms == true;

                    for (int displayIdx = 0; displayIdx < plan.Entries.Count; displayIdx++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var entry = plan.Entries[displayIdx];
                        PdfPage added;

                        if (entry.SourcePageIndex is int srcIdx)
                        {
                            var imported = input.Pages[srcIdx];
                            added = output.AddPage(imported);
                            if (entry.AddedRotationQuarterTurns != 0)
                            {
                                int current = ((added.Rotate % 360) + 360) % 360;
                                int delta = entry.AddedRotationQuarterTurns * 90;
                                added.Rotate = ((current + delta) % 360 + 360) % 360;
                            }
                        }
                        else
                        {
                            added = output.AddPage();
                            added.Width = entry.BlankWidthPoints;
                            added.Height = entry.BlankHeightPoints;
                            if (entry.AddedRotationQuarterTurns != 0)
                            {
                                int delta = entry.AddedRotationQuarterTurns * 90;
                                added.Rotate = ((delta % 360) + 360) % 360;
                            }
                        }

                        var pageAnnotations = plan.Annotations.Where(a => a.PageIndex == displayIdx).ToList();
                        var pageRedactions = burnRedactions
                            ? pageAnnotations.Where(a => a.Kind == AnnotationKind.Redaction).ToList()
                            : [];
                        var pageTextEdits = plan.TextEdits.Where(e => e.PageIndex == displayIdx).ToList();
                        var pageFields = plan.FormFields.Where(f => f.PageIndex == displayIdx).ToList();

                        // 1. Burn true redactions & strip replaced/deleted inline text blocks from content stream first
                        if (pageRedactions.Count > 0)
                        {
                            var redactionBoxes = pageRedactions
                                .Select(r => NormalizeRect(r.BoundsPt))
                                .Select(r => new PdfRect(r.Left - 2.0, r.Top - 2.0, r.Right + 2.0, r.Bottom + 2.0))
                                .ToList();
                            StripRegionsFromPage(output, added, redactionBoxes, displayIdx + 1, stripNonTextContent: true);
                        }

                        if (pageTextEdits.Count > 0)
                        {
                            var editBoxes = pageTextEdits
                                .Select(e => NormalizeRect(e.OriginalBoundsPt))
                                .Select(r => new PdfRect(r.Left - 0.5, r.Top - 0.5, r.Right + 0.5, r.Bottom + 0.5))
                                .ToList();
                            StripRegionsFromPage(output, added, editBoxes, displayIdx + 1, stripNonTextContent: false);
                        }

                        // 2. Render visual annotations, committed text edits, redaction blackouts, and form values
                        bool hasNonRedactionAnnots = pageAnnotations.Any(a => a.Kind != AnnotationKind.Redaction);
                        bool hasTextEditReplacements = pageTextEdits.Any(e => !string.IsNullOrEmpty(e.NewText));
                        if (hasNonRedactionAnnots || pageRedactions.Count > 0 || hasTextEditReplacements || (flattenForms && pageFields.Count > 0))
                        {
                            using var gfx = XGraphics.FromPdfPage(added, XGraphicsPdfPageOptions.Append);
                            var pageBox = GetEffectivePageBox(added);
                            double mediaH = added.Height.Point;
                            int pageRotate = ((added.Rotate % 360) + 360) % 360;
                            XGraphicsState? rotState = null;
                            switch (pageRotate)
                            {
                                case 90:
                                    rotState = gfx.Save();
                                    gfx.TranslateTransform(pageBox.Left, mediaH - pageBox.Top);
                                    gfx.RotateTransform(-90);
                                    break;
                                case 180:
                                    rotState = gfx.Save();
                                    gfx.TranslateTransform(pageBox.Right, mediaH - pageBox.Top);
                                    gfx.RotateTransform(-180);
                                    break;
                                case 270:
                                    rotState = gfx.Save();
                                    gfx.TranslateTransform(pageBox.Right, mediaH - pageBox.Bottom);
                                    gfx.RotateTransform(90);
                                    break;
                                default:
                                {
                                    double dx0 = pageBox.Left;
                                    double dy0 = mediaH - pageBox.Bottom;
                                    if (Math.Abs(dx0) > 1e-6 || Math.Abs(dy0) > 1e-6)
                                    {
                                        rotState = gfx.Save();
                                        gfx.TranslateTransform(dx0, dy0);
                                    }
                                    break;
                                }
                            }

                            try
                            {
                                foreach (var edit in pageTextEdits)
                                {
                                    if (!string.IsNullOrEmpty(edit.NewText))
                                    {
                                        DrawTextEdit(gfx, edit);
                                    }
                                }

                                foreach (var ann in pageAnnotations)
                                {
                                    if (ann.Kind == AnnotationKind.Redaction) continue;
                                    DrawAnnotation(gfx, ann);
                                }

                                foreach (var redaction in pageRedactions)
                                {
                                    var r = NormalizeRect(redaction.BoundsPt);
                                    gfx.DrawRectangle(XBrushes.Black, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                                }

                                if (flattenForms)
                                {
                                    foreach (var field in pageFields)
                                    {
                                        DrawFlattenedField(gfx, field);
                                    }
                                }
                            }
                            finally
                            {
                                if (rotState is not null)
                                {
                                    gfx.Restore(rotState);
                                }
                            }
                        }

                        // 3. Persist or flatten AcroForm widget annotations
                        if (flattenForms)
                        {
                            RemoveWidgetAnnotations(added);
                        }
                        else if (pageFields.Count > 0)
                        {
                            ApplyFormFieldsToPage(output, added, pageFields);
                        }
                    }

                    if (flattenForms)
                    {
                        output.Internals.Catalog.Elements.Remove("/AcroForm");
                    }

                    // 4. Password protection & permissions
                    if (!string.IsNullOrEmpty(saveOptions?.UserPassword) || !string.IsNullOrEmpty(saveOptions?.OwnerPassword))
                    {
                        string? userPwd = saveOptions?.UserPassword;
                        string ownerPwd = !string.IsNullOrEmpty(saveOptions?.OwnerPassword)
                            ? saveOptions!.OwnerPassword!
                            : userPwd!;

                        // PdfSharpCore 1.3.67 supports None, Encrypted40Bit, and Encrypted128Bit (highest available).
                        output.SecuritySettings.DocumentSecurityLevel = saveOptions?.UseAes256 != false
                            ? PdfDocumentSecurityLevel.Encrypted128Bit
                            : PdfDocumentSecurityLevel.Encrypted40Bit;
                        if (!string.IsNullOrEmpty(userPwd))
                        {
                            output.SecuritySettings.UserPassword = userPwd;
                        }
                        output.SecuritySettings.OwnerPassword = ownerPwd;

                        bool permitPrint = saveOptions?.PermitPrint ?? true;
                        output.SecuritySettings.PermitPrint = permitPrint;
                        output.SecuritySettings.PermitFullQualityPrint = permitPrint && (saveOptions?.PermitFullQualityPrint ?? true);
                        output.SecuritySettings.PermitModifyDocument = saveOptions?.PermitModifyDocument ?? true;
                        output.SecuritySettings.PermitAnnotations = saveOptions?.PermitAnnotations ?? true;
                        output.SecuritySettings.PermitFormsFill = saveOptions?.PermitFormsFill ?? true;
                        output.SecuritySettings.PermitExtractContent = saveOptions?.PermitExtractContent ?? true;
                        output.SecuritySettings.PermitAssembleDocument = saveOptions?.PermitAssembleDocument ?? true;
                        output.SecuritySettings.PermitAccessibilityExtractContent = saveOptions?.PermitAccessibilityExtractContent ?? true;
                    }

                    output.Save(tempPath);
                }

                var tempInfo = new FileInfo(tempPath);
                if (!tempInfo.Exists || tempInfo.Length == 0)
                {
                    throw new IOException("Atomic save verification failed.");
                }

                File.Move(tempPath, targetFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
                }
            }
        }, ct);
    }


    private static PdfDocument OpenPdf(string path, string? password, PdfDocumentOpenMode mode)
    {
        return string.IsNullOrEmpty(password)
            ? PdfReader.Open(path, mode)
            : PdfReader.Open(path, password, mode);
    }

    private static PdfDictionary? ResolveDictionary(PdfItem? item) => item switch
    {
        PdfReference reference => reference.Value as PdfDictionary,
        PdfDictionary dict => dict,
        _ => null
    };

    private static PdfRect GetEffectivePageBox(PdfPage page)
    {
        bool hasCrop = page.Elements.ContainsKey("/CropBox") && !page.CropBox.IsEmpty;
        var box = hasCrop ? page.CropBox : page.MediaBox;
        double boxW = Math.Abs(box.X2 - box.X1);
        double boxH = Math.Abs(box.Y2 - box.Y1);
        return boxW > 0 && boxH > 0
            ? new PdfRect(Math.Min(box.X1, box.X2), Math.Min(box.Y1, box.Y2), Math.Max(box.X1, box.X2), Math.Max(box.Y1, box.Y2))
            : new PdfRect(0, 0, page.Width.Point, page.Height.Point);
    }

    private static (double X, double Y) ToPdfPoint(double dx, double dy, PdfRect pageBox, int pageRotate)
    {
        return pageRotate switch
        {
            90 => (pageBox.Left + dy, pageBox.Top + dx),
            180 => (pageBox.Right - dx, pageBox.Top + dy),
            270 => (pageBox.Right - dy, pageBox.Bottom - dx),
            _ => (pageBox.Left + dx, pageBox.Bottom - dy)
        };
    }

    private static PdfRect ParseTopLeftRect(PdfArray? rectArray, PdfRect pageBox, int pageRotate)
    {
        if (rectArray is null || rectArray.Elements.Count < 4)
        {
            return new PdfRect(0, 0, 0, 0);
        }

        double x1 = GetReal(rectArray.Elements[0]);
        double y1 = GetReal(rectArray.Elements[1]);
        double x2 = GetReal(rectArray.Elements[2]);
        double y2 = GetReal(rectArray.Elements[3]);

        var d1 = ToDisplayPoint(Math.Min(x1, x2), Math.Min(y1, y2), pageBox, pageRotate);
        var d2 = ToDisplayPoint(Math.Max(x1, x2), Math.Max(y1, y2), pageBox, pageRotate);
        return new PdfRect(
            Math.Min(d1.X, d2.X),
            Math.Min(d1.Y, d2.Y),
            Math.Max(d1.X, d2.X),
            Math.Max(d1.Y, d2.Y));
    }

    private static double GetReal(PdfItem item) => item switch
    {
        PdfReal r => r.Value,
        PdfInteger i => i.Value,
        _ => 0
    };

    private static PdfRect NormalizeRect(PdfRect r) => new(
        Math.Min(r.Left, r.Right),
        Math.Min(r.Top, r.Bottom),
        Math.Max(r.Left, r.Right),
        Math.Max(r.Top, r.Bottom));


    private static XColor ParseColor(string hex, XColor fallback, byte? alphaOverride = null)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean[0..2], NumberStyles.HexNumber, null, out byte r) &&
            byte.TryParse(clean[2..4], NumberStyles.HexNumber, null, out byte g) &&
            byte.TryParse(clean[4..6], NumberStyles.HexNumber, null, out byte b))
        {
            return XColor.FromArgb(alphaOverride ?? 255, r, g, b);
        }
        return fallback;
    }
}
