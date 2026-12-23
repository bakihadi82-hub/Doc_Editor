using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace PdfStudio.Core.Formats.Pptx;

/// <summary>
/// Native OpenXML (.pptx) presentation reader extracting slide dimensions, backgrounds,
/// shapes, styled text, tables, embedded images, and speaker notes without Office installed.
/// </summary>
public static class PptxPresentationService
{
    private const double EmusPerPx = 9525.0; // 914400 EMUs/in / 96 px/in

    public static Task<PptxPresentationData> LoadAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            byte[] bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes, writable: false);
            using var doc = PresentationDocument.Open(ms, isEditable: false);

            var deck = new PptxPresentationData();
            var presPart = doc.PresentationPart
                ?? throw new InvalidDataException("PPTX package is missing a presentation part.");

            if (presPart.Presentation?.SlideSize is { } sz)
            {
                if (sz.Cx?.Value > 0) deck.SlideWidthPx = sz.Cx.Value / EmusPerPx;
                if (sz.Cy?.Value > 0) deck.SlideHeightPx = sz.Cy.Value / EmusPerPx;
            }

            var slideIds = presPart.Presentation?.SlideIdList?.Elements<P.SlideId>().ToList() ?? [];
            int number = 1;
            foreach (var sId in slideIds)
            {
                ct.ThrowIfCancellationRequested();
                if (sId.RelationshipId?.Value is not { Length: > 0 } relId) continue;
                if (presPart.GetPartById(relId) is not SlidePart slidePart) continue;

                var slideData = ParseSlide(slidePart, number++);
                deck.Slides.Add(slideData);
            }

            if (deck.Slides.Count == 0)
                deck.Slides.Add(new PptxSlideData { SlideNumber = 1, Title = "Empty Presentation" });

            return deck;
        }, ct);
    }

    private static PptxSlideData ParseSlide(SlidePart slidePart, int slideNumber)
    {
        var slide = new PptxSlideData { SlideNumber = slideNumber };
        var cSld = slidePart.Slide?.CommonSlideData;

        if (cSld?.Background?.BackgroundProperties is { } bgProps)
        {
            if (ExtractSolidFillHex(bgProps.GetFirstChild<A.SolidFill>()) is { } bgHex)
                slide.BackgroundHex = bgHex;
            if (bgProps.GetFirstChild<A.BlipFill>()?.Blip?.Embed?.Value is { Length: > 0 } bgRel)
                slide.BackgroundImageBytes = ReadPartBytes(slidePart, bgRel);
        }

        var shapeTree = cSld?.ShapeTree;
        if (shapeTree is not null)
        {
            foreach (var child in shapeTree.ChildElements)
            {
                if (child is P.Shape sp)
                {
                    var el = ParseShape(sp);
                    if (el is not null)
                    {
                        if (string.IsNullOrEmpty(slide.Title))
                        {
                            var ph = sp.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape;
                            if (ph?.Type?.Value == P.PlaceholderValues.Title ||
                                ph?.Type?.Value == P.PlaceholderValues.CenteredTitle)
                            {
                                slide.Title = string.Join(" ", el.Paragraphs.Select(p => p.PlainText)).Trim();
                            }
                        }
                        slide.Elements.Add(el);
                    }
                }
                else if (child is P.Picture pic)
                {
                    var el = ParsePicture(pic, slidePart);
                    if (el is not null) slide.Elements.Add(el);
                }
                else if (child is P.GraphicFrame gf)
                {
                    var el = ParseTableFrame(gf);
                    if (el is not null) slide.Elements.Add(el);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(slide.Title))
        {
            string? firstText = slide.Elements
                .SelectMany(e => e.Paragraphs)
                .Select(p => p.PlainText.Trim())
                .FirstOrDefault(t => t.Length > 0);
            slide.Title = !string.IsNullOrWhiteSpace(firstText)
                ? (firstText.Length > 40 ? firstText[..40] + "…" : firstText)
                : $"Slide {slideNumber}";
        }

        if (slidePart.NotesSlidePart?.NotesSlide is { } notes)
        {
            var noteLines = notes.Descendants<A.Paragraph>()
                .Select(p => string.Concat(p.Descendants<A.Text>().Select(t => t.Text)).Trim())
                .Where(t => t.Length > 0 && !int.TryParse(t, out _))
                .ToList();
            slide.SpeakerNotes = string.Join("\n", noteLines);
        }

        return slide;
    }

    private static PptxSlideElement? ParseShape(P.Shape sp)
    {
        var xfrm = sp.ShapeProperties?.Transform2D;
        var el = new PptxSlideElement
        {
            Kind = PptxElementKind.Shape,
            X = (xfrm?.Offset?.X?.Value ?? 0) / EmusPerPx,
            Y = (xfrm?.Offset?.Y?.Value ?? 0) / EmusPerPx,
            Width = (xfrm?.Extents?.Cx?.Value ?? 0) / EmusPerPx,
            Height = (xfrm?.Extents?.Cy?.Value ?? 0) / EmusPerPx,
            FillHex = ExtractSolidFillHex(sp.ShapeProperties?.GetFirstChild<A.SolidFill>()),
            StrokeHex = ExtractSolidFillHex(sp.ShapeProperties?.GetFirstChild<A.Outline>()?.GetFirstChild<A.SolidFill>()),
            StrokeWidthPx = (sp.ShapeProperties?.GetFirstChild<A.Outline>()?.Width?.Value ?? 0) / EmusPerPx
        };

        if (sp.TextBody is { } tb)
        {
            foreach (var p in tb.Elements<A.Paragraph>())
            {
                var para = new PptxTextParagraph
                {
                    Alignment = p.ParagraphProperties?.Alignment?.Value switch
                    {
                        var a when a == A.TextAlignmentTypeValues.Center => "Center",
                        var a when a == A.TextAlignmentTypeValues.Right => "Right",
                        _ => "Left"
                    },
                    IsBullet = p.ParagraphProperties?.GetFirstChild<A.CharacterBullet>() is not null ||
                               p.ParagraphProperties?.GetFirstChild<A.AutoNumberedBullet>() is not null
                };

                foreach (var child in p.ChildElements)
                {
                    if (child is A.Run r && !string.IsNullOrEmpty(r.Text?.Text))
                    {
                        var rp = r.RunProperties;
                        para.Runs.Add(new PptxTextRun
                        {
                            Text = r.Text.Text,
                            FontFamily = rp?.GetFirstChild<A.LatinFont>()?.Typeface?.Value ?? "Calibri",
                            FontSizePt = rp?.FontSize?.Value is int fs ? fs / 100.0 : 18.0,
                            IsBold = rp?.Bold?.Value == true,
                            IsItalic = rp?.Italic?.Value == true,
                            ColorHex = ExtractSolidFillHex(rp?.GetFirstChild<A.SolidFill>()) ?? "#1F1F1F"
                        });
                    }
                    else if (child is A.Break)
                    {
                        para.Runs.Add(new PptxTextRun { Text = "\n" });
                    }
                }
                el.Paragraphs.Add(para);
            }
        }

        if (el.Width <= 0 && el.Height <= 0 && el.Paragraphs.Count == 0) return null;
        return el;
    }

    private static PptxSlideElement? ParsePicture(P.Picture pic, SlidePart slidePart)
    {
        string? relId = pic.BlipFill?.Blip?.Embed?.Value;
        if (string.IsNullOrWhiteSpace(relId)) return null;
        byte[]? imgBytes = ReadPartBytes(slidePart, relId);
        if (imgBytes is null || imgBytes.Length == 0) return null;

        var xfrm = pic.ShapeProperties?.Transform2D;
        return new PptxSlideElement
        {
            Kind = PptxElementKind.Image,
            X = (xfrm?.Offset?.X?.Value ?? 0) / EmusPerPx,
            Y = (xfrm?.Offset?.Y?.Value ?? 0) / EmusPerPx,
            Width = (xfrm?.Extents?.Cx?.Value ?? 0) / EmusPerPx,
            Height = (xfrm?.Extents?.Cy?.Value ?? 0) / EmusPerPx,
            ImageBytes = imgBytes
        };
    }

    private static PptxSlideElement? ParseTableFrame(P.GraphicFrame gf)
    {
        var tbl = gf.Graphic?.GraphicData?.GetFirstChild<A.Table>();
        if (tbl is null) return null;
        var xfrm = gf.Transform;
        var el = new PptxSlideElement
        {
            Kind = PptxElementKind.Table,
            X = (xfrm?.Offset?.X?.Value ?? 0) / EmusPerPx,
            Y = (xfrm?.Offset?.Y?.Value ?? 0) / EmusPerPx,
            Width = (xfrm?.Extents?.Cx?.Value ?? 0) / EmusPerPx,
            Height = (xfrm?.Extents?.Cy?.Value ?? 0) / EmusPerPx
        };

        foreach (var tr in tbl.Elements<A.TableRow>())
        {
            var rowVals = new List<string>();
            foreach (var tc in tr.Elements<A.TableCell>())
            {
                string txt = string.Join(" ", tc.TextBody?.Descendants<A.Text>().Select(t => t.Text) ?? []);
                rowVals.Add(txt.Trim());
            }
            el.TableRows.Add(rowVals);
        }
        return el.TableRows.Count > 0 ? el : null;
    }

    private static byte[]? ReadPartBytes(SlidePart slidePart, string relId)
    {
        if (!slidePart.TryGetPartById(relId, out var part) || part is not ImagePart imgPart)
            return null;
        using var stream = imgPart.GetStream(FileMode.Open, FileAccess.Read);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static string? ExtractSolidFillHex(A.SolidFill? solidFill)
    {
        string? rgb = solidFill?.RgbColorModelHex?.Val?.Value;
        return !string.IsNullOrWhiteSpace(rgb) && rgb.Length == 6 ? "#" + rgb.ToUpperInvariant() : null;
    }
}
