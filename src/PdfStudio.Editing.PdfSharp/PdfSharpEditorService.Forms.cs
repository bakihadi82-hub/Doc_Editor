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


public sealed partial class PdfSharpEditorService : IPdfEditorService
{
    public Task<IReadOnlyList<PdfFormField>> ReadFormFieldsAsync(string filePath, string? password = null, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<PdfFormField>>(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var doc = OpenPdf(filePath, password, PdfDocumentOpenMode.Import);
            var result = new List<PdfFormField>();

            for (int pageIdx = 0; pageIdx < doc.PageCount; pageIdx++)
            {
                ct.ThrowIfCancellationRequested();
                var page = doc.Pages[pageIdx];
                var pageBox = GetEffectivePageBox(page);
                int pageRotate = ((page.Rotate % 360) + 360) % 360;

                if (page.Elements["/Annots"] is not PdfArray annots)
                {
                    continue;
                }

                foreach (var item in annots.Elements)
                {
                    var dict = ResolveDictionary(item);
                    if (dict is null) continue;

                    string? subtype = dict.Elements.GetName("/Subtype");
                    if (!string.Equals(subtype, "/Widget", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var parent = ResolveDictionary(dict.Elements["/Parent"]);
                    string ft = dict.Elements.GetName("/FT");
                    if (string.IsNullOrEmpty(ft) && parent is not null)
                    {
                        ft = parent.Elements.GetName("/FT");
                    }

                    string name = dict.Elements.GetString("/T");
                    if (string.IsNullOrEmpty(name) && parent is not null)
                    {
                        name = parent.Elements.GetString("/T");
                    }
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = $"Field_{pageIdx + 1}_{result.Count + 1}";
                    }

                    var kind = ft switch
                    {
                        "/Btn" => PdfFormFieldKind.CheckBox,
                        "/Ch" => PdfFormFieldKind.Choice,
                        _ => PdfFormFieldKind.Text
                    };

                    var boundsPt = ParseTopLeftRect(dict.Elements.GetArray("/Rect"), pageBox, pageRotate);
                    int ff = dict.Elements.GetInteger("/Ff");
                    if (ff == 0 && parent is not null)
                    {
                        ff = parent.Elements.GetInteger("/Ff");
                    }
                    bool isReadOnly = (ff & 1) != 0;

                    string value = dict.Elements.GetString("/V");
                    if (string.IsNullOrEmpty(value) && parent is not null)
                    {
                        value = parent.Elements.GetString("/V");
                    }

                    string apState = dict.Elements.GetName("/AS");
                    bool isChecked = kind == PdfFormFieldKind.CheckBox &&
                        (!string.Equals(apState, "/Off", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(apState) ||
                         string.Equals(value, "Yes", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(value, "/Yes", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(value, "On", StringComparison.OrdinalIgnoreCase));

                    result.Add(new PdfFormField
                    {
                        Name = name,
                        Kind = kind,
                        PageIndex = pageIdx,
                        BoundsPt = boundsPt,
                        Value = value,
                        IsChecked = isChecked,
                        IsReadOnly = isReadOnly
                    });
                }
            }

            return result;
        }, ct);
    }


    private static void DrawFlattenedField(XGraphics gfx, PdfFormField field)
    {
        var rect = NormalizeRect(field.BoundsPt);
        double w = Math.Max(8.0, rect.Right - rect.Left);
        double h = Math.Max(8.0, rect.Bottom - rect.Top);

        if (field.Kind == PdfFormFieldKind.CheckBox)
        {
            gfx.DrawRectangle(new XPen(XColor.FromArgb(255, 75, 85, 99), 1), XBrushes.White, rect.Left, rect.Top, w, h);
            if (field.IsChecked)
            {
                var pen = new XPen(XColor.FromArgb(255, 17, 24, 39), 1.8) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
                gfx.DrawLines(pen, [
                    new XPoint(rect.Left + w * 0.22, rect.Top + h * 0.52),
                    new XPoint(rect.Left + w * 0.44, rect.Top + h * 0.76),
                    new XPoint(rect.Left + w * 0.80, rect.Top + h * 0.24)
                ]);
            }
        }
        else if (!string.IsNullOrEmpty(field.Value))
        {
            double fontSize = Math.Clamp(h * 0.65, 8.0, 14.0);
            var font = ResolveSafeFont("Arial", fontSize, XFontStyle.Regular, gfx);
            gfx.DrawString(field.Value, font, XBrushes.Black, new XRect(rect.Left + 3, rect.Top + 1, Math.Max(4, w - 6), h), XStringFormats.CenterLeft);
        }
    }

    private static void RemoveWidgetAnnotations(PdfPage page)
    {
        if (page.Elements["/Annots"] is not PdfArray annots) return;
        for (int i = annots.Elements.Count - 1; i >= 0; i--)
        {
            var dict = ResolveDictionary(annots.Elements[i]);
            if (dict is not null && string.Equals(dict.Elements.GetName("/Subtype"), "/Widget", StringComparison.Ordinal))
            {
                annots.Elements.RemoveAt(i);
            }
        }
        if (annots.Elements.Count == 0)
        {
            page.Elements.Remove("/Annots");
        }
    }

    private static void ApplyFormFieldsToPage(PdfDocument output, PdfPage page, IReadOnlyList<PdfFormField> fields)
    {
        var pageBox = GetEffectivePageBox(page);
        int pageRotate = ((page.Rotate % 360) + 360) % 360;
        var acroForm = output.Internals.Catalog.Elements.GetDictionary("/AcroForm");
        if (acroForm is null)
        {
            acroForm = new PdfDictionary(output);
            acroForm.Elements["/Fields"] = new PdfArray(output);
            acroForm.Elements["/NeedAppearances"] = new PdfBoolean(true);
            output.Internals.AddObject(acroForm);
            output.Internals.Catalog.Elements["/AcroForm"] = acroForm.Reference!;
        }
        else
        {
            acroForm.Elements["/NeedAppearances"] = new PdfBoolean(true);
        }

        var acroFieldsArray = acroForm.Elements.GetArray("/Fields");
        if (acroFieldsArray is null)
        {
            acroFieldsArray = new PdfArray(output);
            acroForm.Elements["/Fields"] = acroFieldsArray;
        }

        var annots = page.Elements.GetArray("/Annots");
        if (annots is null)
        {
            annots = new PdfArray(output);
            page.Elements["/Annots"] = annots;
        }

        var widgetsByName = new Dictionary<string, PdfDictionary>(StringComparer.Ordinal);
        foreach (var item in annots.Elements)
        {
            var dict = ResolveDictionary(item);
            if (dict is null || !string.Equals(dict.Elements.GetName("/Subtype"), "/Widget", StringComparison.Ordinal))
            {
                continue;
            }
            string name = dict.Elements.GetString("/T");
            if (!string.IsNullOrEmpty(name))
            {
                widgetsByName[name] = dict;
            }
        }

        foreach (var field in fields)
        {
            if (widgetsByName.TryGetValue(field.Name, out var existingWidget))
            {
                if (field.Kind == PdfFormFieldKind.CheckBox)
                {
                    var state = new PdfName(field.IsChecked ? "/Yes" : "/Off");
                    existingWidget.Elements["/V"] = state;
                    existingWidget.Elements["/AS"] = state;
                }
                else
                {
                    existingWidget.Elements["/V"] = new PdfString(field.Value);
                }
                existingWidget.Elements.Remove("/AP");
            }
            else
            {
                var r = NormalizeRect(field.BoundsPt);
                var widget = new PdfDictionary(output);
                widget.Elements["/Type"] = new PdfName("/Annot");
                widget.Elements["/Subtype"] = new PdfName("/Widget");
                widget.Elements["/FT"] = new PdfName(field.Kind switch
                {
                    PdfFormFieldKind.CheckBox => "/Btn",
                    PdfFormFieldKind.Choice => "/Ch",
                    _ => "/Tx"
                });
                widget.Elements["/T"] = new PdfString(field.Name);
                var p1 = ToPdfPoint(r.Left, r.Top, pageBox, pageRotate);
                var p2 = ToPdfPoint(r.Right, r.Bottom, pageBox, pageRotate);
                widget.Elements["/Rect"] = new PdfRectangle(
                    new XPoint(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y)),
                    new XPoint(Math.Max(p1.X, p2.X), Math.Max(p1.Y, p2.Y)));
                if (field.Kind == PdfFormFieldKind.CheckBox)
                {
                    var state = new PdfName(field.IsChecked ? "/Yes" : "/Off");
                    widget.Elements["/V"] = state;
                    widget.Elements["/AS"] = state;
                }
                else
                {
                    widget.Elements["/V"] = new PdfString(field.Value);
                }
                if (page.Reference is not null)
                {
                    widget.Elements["/P"] = page.Reference;
                }

                output.Internals.AddObject(widget);
                annots.Elements.Add(widget.Reference!);
                acroFieldsArray.Elements.Add(widget.Reference!);
            }
        }
    }

    private readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
    {
        public static readonly Matrix2D Identity = new(1, 0, 0, 1, 0, 0);

        public static Matrix2D Multiply(Matrix2D m1, Matrix2D m2) => new(
            m1.A * m2.A + m1.B * m2.C,
            m1.A * m2.B + m1.B * m2.D,
            m1.C * m2.A + m1.D * m2.C,
            m1.C * m2.B + m1.D * m2.D,
            m1.E * m2.A + m1.F * m2.C + m2.E,
            m1.E * m2.B + m1.F * m2.D + m2.F);

        public (double X, double Y) Transform(double x, double y) =>
            (A * x + C * y + E, B * x + D * y + F);
    }

}
