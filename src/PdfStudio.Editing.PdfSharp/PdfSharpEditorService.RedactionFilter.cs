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
    private static SequenceFilterResult FilterContentSequence(
        PdfDocument ownerDoc,
        CSequence sequence,
        byte[]? rawStreamBytes,
        StripGState initialState,
        ResourceScope scope,
        PdfRect pageBox,
        int pageRotate,
        IReadOnlyList<PdfRect> normRedactions,
        int oneBasedPageNumber,
        bool stripNonTextContent,
        HashSet<PdfDictionary> activeForms,
        ref int remappedCounter)
    {
        var filtered = new CSequence();
        var stateStack = new Stack<StripGState>();
        var gs = initialState.Clone();
        var tlm = Matrix2D.Identity;
        var tm = Matrix2D.Identity;
        bool inText = false;
        bool modified = false;
        var remappedXObjects = new Dictionary<string, PdfDictionary>(StringComparer.Ordinal);
        List<byte[]>? rawInlineSlices = rawStreamBytes is not null ? ExtractInlineImageSpans(rawStreamBytes) : null;
        int inlineImageCursor = 0;
        var keptInlineImages = new Dictionary<COperator, byte[]>(ReferenceEqualityComparer.Instance);

        // Path accumulation state for vector path redaction
        var pathOps = new List<COperator>();
        var pathPoints = new List<(double X, double Y)>();
        var pathSegments = new List<PathSegment>();
        var subpaths = new List<List<(double X, double Y)>>();
        List<(double X, double Y)>? currentSubpath = null;
        double curX = 0, curY = 0;
        double startX = 0, startY = 0;
        bool hasCurPoint = false;
        bool pathHasClip = false;
        bool skippingInlineImage = false;

        void ResetPath()
        {
            pathOps.Clear();
            pathPoints.Clear();
            pathSegments.Clear();
            subpaths.Clear();
            currentSubpath = null;
            hasCurPoint = false;
            pathHasClip = false;
        }

        void FlushPathVerbatim()
        {
            foreach (var pOp in pathOps) filtered.Add(pOp);
            ResetPath();
        }

        foreach (var obj in sequence)
        {
            if (obj is not COperator op)
            {
                if (!skippingInlineImage)
                {
                    filtered.Add(obj);
                }
                continue;
            }

            string name = op.OpCode.Name;

            if (skippingInlineImage)
            {
                if (name == "EI")
                {
                    skippingInlineImage = false;
                }
                continue;
            }

            switch (name)
            {
                case "q":
                    FlushPathVerbatim();
                    stateStack.Push(gs.Clone());
                    filtered.Add(op);
                    break;

                case "Q":
                    FlushPathVerbatim();
                    if (stateStack.Count > 0) gs = stateStack.Pop();
                    filtered.Add(op);
                    break;

                case "cm":
                    FlushPathVerbatim();
                    if (TryReadMatrix(op.Operands, out var cmMat))
                    {
                        gs.Ctm = Matrix2D.Multiply(cmMat, gs.Ctm);
                    }
                    filtered.Add(op);
                    break;

                case "w":
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && TryReadNumber(op.Operands[0], out double lw))
                    {
                        gs.LineWidth = Math.Abs(lw);
                    }
                    filtered.Add(op);
                    break;

                case "Tc":
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && TryReadNumber(op.Operands[0], out double tcVal))
                    {
                        gs.CharSpacing = tcVal;
                    }
                    filtered.Add(op);
                    break;

                case "Tw":
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && TryReadNumber(op.Operands[0], out double twVal))
                    {
                        gs.WordSpacing = twVal;
                    }
                    filtered.Add(op);
                    break;

                case "Tz":
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && TryReadNumber(op.Operands[0], out double tzVal))
                    {
                        gs.HorizontalScale = tzVal;
                    }
                    filtered.Add(op);
                    break;

                case "BT":
                    FlushPathVerbatim();
                    inText = true;
                    tlm = Matrix2D.Identity;
                    tm = Matrix2D.Identity;
                    filtered.Add(op);
                    break;

                case "ET":
                    FlushPathVerbatim();
                    inText = false;
                    filtered.Add(op);
                    break;

                case "Tf":
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && op.Operands[0] is CName fontCName)
                    {
                        gs.FontName = fontCName.Name;
                    }
                    if (op.Operands.Count >= 2 && TryReadNumber(op.Operands[1], out double tfSize))
                    {
                        gs.FontSize = tfSize;
                    }
                    filtered.Add(op);
                    break;

                case "TL":
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && TryReadNumber(op.Operands[0], out double tlVal))
                    {
                        gs.Leading = tlVal;
                    }
                    filtered.Add(op);
                    break;

                case "Tm":
                    FlushPathVerbatim();
                    if (TryReadMatrix(op.Operands, out var newTm))
                    {
                        tlm = newTm;
                        tm = newTm;
                    }
                    filtered.Add(op);
                    break;

                case "Td":
                case "TD":
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 2 &&
                        TryReadNumber(op.Operands[0], out double tx) &&
                        TryReadNumber(op.Operands[1], out double ty))
                    {
                        if (name == "TD") gs.Leading = -ty;
                        var tr = new Matrix2D(1, 0, 0, 1, tx, ty);
                        tlm = Matrix2D.Multiply(tr, tlm);
                        tm = tlm;
                    }
                    filtered.Add(op);
                    break;

                case "T*":
                {
                    FlushPathVerbatim();
                    var tr = new Matrix2D(1, 0, 0, 1, 0, -gs.Leading);
                    tlm = Matrix2D.Multiply(tr, tlm);
                    tm = tlm;
                    filtered.Add(op);
                    break;
                }

                case "'":
                case "\"":
                {
                    FlushPathVerbatim();
                    if (name == "\"" &&
                        op.Operands.Count >= 2 &&
                        TryReadNumber(op.Operands[0], out double aw) &&
                        TryReadNumber(op.Operands[1], out double ac))
                    {
                        gs.WordSpacing = aw;
                        gs.CharSpacing = ac;
                    }

                    var tr = new Matrix2D(1, 0, 0, 1, 0, -gs.Leading);
                    tlm = Matrix2D.Multiply(tr, tlm);
                    tm = tlm;

                    int strIdx = name == "\"" ? 2 : 0;
                    if (op.Operands.Count > strIdx && op.Operands[strIdx] is CString cStr)
                    {
                        var combined = inText ? Matrix2D.Multiply(tm, gs.Ctm) : gs.Ctm;
                        var resolvedMetrics = scope.ResolveFont(gs.FontName);
                        var metrics = resolvedMetrics ?? PdfFontMetrics.Default;
                        var strRes = FilterCString(cStr, combined, gs, metrics, resolvedMetrics is not null, pageBox, pageRotate, normRedactions);

                        if (!strRes.AnyRemoved)
                        {
                            filtered.Add(op);
                        }
                        else
                        {
                            modified = true;
                            if (name == "\"" && op.Operands.Count >= 2)
                            {
                                var opTw = OpCodes.OperatorFromName("Tw");
                                opTw.Operands.Add(op.Operands[0]);
                                filtered.Add(opTw);

                                var opTc = OpCodes.OperatorFromName("Tc");
                                opTc.Operands.Add(op.Operands[1]);
                                filtered.Add(opTc);
                            }

                            filtered.Add(OpCodes.OperatorFromName("T*"));
                            if (strRes.TjArray is not null && strRes.TjArray.Count > 0)
                            {
                                var tjOp = OpCodes.OperatorFromName("TJ");
                                tjOp.Operands.Add((CObject)strRes.TjArray);
                                filtered.Add(tjOp);
                            }
                        }

                        tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, strRes.TotalAdvance, 0), tm);
                    }
                    else
                    {
                        filtered.Add(op);
                    }
                    break;
                }

                case "Tj":
                {
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && op.Operands[0] is CString cStr)
                    {
                        var combined = inText ? Matrix2D.Multiply(tm, gs.Ctm) : gs.Ctm;
                        var resolvedMetrics = scope.ResolveFont(gs.FontName);
                        var metrics = resolvedMetrics ?? PdfFontMetrics.Default;
                        var strRes = FilterCString(cStr, combined, gs, metrics, resolvedMetrics is not null, pageBox, pageRotate, normRedactions);

                        if (!strRes.AnyRemoved)
                        {
                            filtered.Add(op);
                        }
                        else
                        {
                            modified = true;
                            if (strRes.TjArray is not null && strRes.TjArray.Count > 0)
                            {
                                var tjOp = OpCodes.OperatorFromName("TJ");
                                tjOp.Operands.Add((CObject)strRes.TjArray);
                                filtered.Add(tjOp);
                            }
                        }

                        tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, strRes.TotalAdvance, 0), tm);
                    }
                    else
                    {
                        filtered.Add(op);
                    }
                    break;
                }

                case "TJ":
                {
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && op.Operands[0] is CArray arr)
                    {
                        var combined = inText ? Matrix2D.Multiply(tm, gs.Ctm) : gs.Ctm;
                        var resolvedMetrics = scope.ResolveFont(gs.FontName);
                        var metrics = resolvedMetrics ?? PdfFontMetrics.Default;
                        bool fontKnown = resolvedMetrics is not null;
                        double absFs = Math.Abs(gs.FontSize) > 0 ? Math.Abs(gs.FontSize) : 12.0;
                        double fsSign = gs.FontSize < 0 ? -1.0 : 1.0;
                        double hScale = gs.HorizontalScale / 100.0;
                        double xOffset = 0.0;
                        bool anyRemoved = false;
                        bool anyTextKept = false;
                        var newArr = new CArray();

                        foreach (var elem in arr)
                        {
                            if (elem is CString cs)
                            {
                                var shifted = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, xOffset, 0), combined);
                                var strRes = FilterCString(cs, shifted, gs, metrics, fontKnown, pageBox, pageRotate, normRedactions);
                                if (strRes.AnyRemoved)
                                {
                                    anyRemoved = true;
                                    if (strRes.AnyKept) anyTextKept = true;
                                    if (strRes.TjArray is not null)
                                    {
                                        foreach (var item in strRes.TjArray)
                                        {
                                            newArr.Add(item);
                                        }
                                    }
                                }
                                else
                                {
                                    anyTextKept = true;
                                    newArr.Add(cs);
                                }
                                xOffset += strRes.TotalAdvance;
                            }
                            else if (TryReadNumber(elem, out double adj))
                            {
                                xOffset -= fsSign * (adj / 1000.0) * absFs * hScale;
                                newArr.Add(elem);
                            }
                            else
                            {
                                newArr.Add(elem);
                            }
                        }

                        tm = Matrix2D.Multiply(new Matrix2D(1, 0, 0, 1, xOffset, 0), tm);
                        if (!anyRemoved)
                        {
                            filtered.Add(op);
                        }
                        else
                        {
                            modified = true;
                            if (anyTextKept)
                            {
                                var rebuilt = OpCodes.OperatorFromName("TJ");
                                rebuilt.Operands.Add((CObject)newArr);
                                filtered.Add(rebuilt);
                            }
                            else if (Math.Abs(xOffset) > 1e-6)
                            {
                                double totalTj = -(xOffset * 1000.0) / (fsSign * absFs * (Math.Abs(hScale) > 1e-9 ? hScale : 1.0));
                                var advanceArr = new CArray();
                                advanceArr.Add(new CReal { Value = Math.Round(totalTj, 3) });
                                var advanceOp = OpCodes.OperatorFromName("TJ");
                                advanceOp.Operands.Add((CObject)advanceArr);
                                filtered.Add(advanceOp);
                            }
                        }
                    }
                    else
                    {
                        filtered.Add(op);
                    }
                    break;
                }

                case "Do":
                {
                    FlushPathVerbatim();
                    if (op.Operands.Count >= 1 && op.Operands[0] is CName xObjCName)
                    {
                        var xObjDict = scope.ResolveXObject(xObjCName.Name, out _);
                        if (xObjDict is null)
                        {
                            filtered.Add(op);
                            break;
                        }

                        string subtype = xObjDict.Elements.GetName("/Subtype");
                        if (string.Equals(subtype, "/Image", StringComparison.Ordinal))
                        {
                            if (stripNonTextContent)
                            {
                                var imgBox = TransformUnitSquareToDisplayBox(gs.Ctm, pageBox, pageRotate);
                                if (IntersectsAny(imgBox, normRedactions))
                                {
                                    modified = true;
                                    break;
                                }
                            }
                            filtered.Add(op);
                            break;
                        }

                        if (string.Equals(subtype, "/Form", StringComparison.Ordinal))
                        {
                            if (!activeForms.Add(xObjDict))
                            {
                                filtered.Add(op);
                                break;
                            }

                            try
                            {
                                var formMatrix = ReadPdfArrayMatrix(xObjDict.Elements.GetArray("/Matrix"));
                                var formCtm = Matrix2D.Multiply(formMatrix, gs.Ctm);

                                bool shouldInspect = true;
                                var bboxArr = xObjDict.Elements.GetArray("/BBox");
                                if (TryReadPdfRectArray(bboxArr, out var bboxRect) &&
                                    bboxRect.Right > bboxRect.Left &&
                                    bboxRect.Bottom > bboxRect.Top)
                                {
                                    var bboxDisplay = TransformPdfRectToDisplayBox(bboxRect, formCtm, pageBox, pageRotate);
                                    if (!IntersectsAny(bboxDisplay, normRedactions))
                                    {
                                        shouldInspect = false;
                                    }
                                }

                                if (!shouldInspect || xObjDict.Stream is null)
                                {
                                    filtered.Add(op);
                                    break;
                                }

                                CSequence formSeq;
                                byte[] rawBytes;
                                try
                                {
                                    rawBytes = xObjDict.Stream.UnfilteredValue;
                                    formSeq = rawBytes.Length == 0 ? new CSequence() : ContentReader.ReadContent(rawBytes);
                                }
                                catch (Exception ex)
                                {
                                    throw new InvalidOperationException(
                                        $"Failed to parse PDF Form XObject '{xObjCName.Name}' on page {oneBasedPageNumber} for true redaction: {ex.Message}",
                                        ex);
                                }

                                var formScope = new ResourceScope(xObjDict.Elements.GetDictionary("/Resources"), scope);
                                var formInitial = gs.Clone();
                                formInitial.Ctm = formCtm;
                                byte[]? formRawForBi = ContainsInlineImageOperator(formSeq) ? rawBytes : null;
                                var formResult = FilterContentSequence(
                                    ownerDoc,
                                    formSeq,
                                    formRawForBi,
                                    formInitial,
                                    formScope,
                                    pageBox,
                                    pageRotate,
                                    normRedactions,
                                    oneBasedPageNumber,
                                    stripNonTextContent,
                                    activeForms,
                                    ref remappedCounter);

                                if (!formResult.Modified)
                                {
                                    filtered.Add(op);
                                    break;
                                }

                                modified = true;
                                var clonedForm = CloneFormWithFilteredContent(
                                    ownerDoc,
                                    xObjDict,
                                    formResult.Sequence,
                                    formResult.KeptInlineImages,
                                    formResult.RemappedXObjects);

                                string baseName = xObjCName.Name.StartsWith('/') ? xObjCName.Name : "/" + xObjCName.Name;
                                string uniqueName;
                                do
                                {
                                    remappedCounter++;
                                    uniqueName = $"{baseName}_redacted_{remappedCounter}";
                                }
                                while (scope.ContainsXObjectName(uniqueName) || remappedXObjects.ContainsKey(uniqueName));

                                remappedXObjects[uniqueName] = clonedForm;
                                var newDoOp = OpCodes.OperatorFromName("Do");
                                newDoOp.Operands.Add(new CName(uniqueName));
                                filtered.Add(newDoOp);
                            }
                            finally
                            {
                                activeForms.Remove(xObjDict);
                            }
                            break;
                        }
                    }

                    filtered.Add(op);
                    break;
                }

                case "BI":
                {
                    FlushPathVerbatim();
                    int biIdx = inlineImageCursor++;
                    if (stripNonTextContent)
                    {
                        var imgBox = TransformUnitSquareToDisplayBox(gs.Ctm, pageBox, pageRotate);
                        if (IntersectsAny(imgBox, normRedactions))
                        {
                            skippingInlineImage = true;
                            modified = true;
                            break;
                        }
                    }
                    if (rawInlineSlices is not null && biIdx < rawInlineSlices.Count)
                    {
                        keptInlineImages[op] = rawInlineSlices[biIdx];
                    }
                    filtered.Add(op);
                    break;
                }

                // Path construction & clipping modifiers
                case "m":
                    pathOps.Add(op);
                    if (op.Operands.Count >= 2 &&
                        TryReadNumber(op.Operands[0], out double mx) &&
                        TryReadNumber(op.Operands[1], out double my))
                    {
                        if (currentSubpath is { Count: > 0 })
                        {
                            subpaths.Add(currentSubpath);
                        }
                        currentSubpath = [(mx, my)];
                        curX = mx; curY = my;
                        startX = mx; startY = my;
                        hasCurPoint = true;
                        pathPoints.Add((mx, my));
                    }
                    break;

                case "l":
                    pathOps.Add(op);
                    if (op.Operands.Count >= 2 &&
                        TryReadNumber(op.Operands[0], out double lx) &&
                        TryReadNumber(op.Operands[1], out double ly))
                    {
                        if (hasCurPoint) pathSegments.Add(new PathSegment(curX, curY, lx, ly));
                        currentSubpath ??= hasCurPoint ? [(curX, curY)] : [];
                        currentSubpath.Add((lx, ly));
                        curX = lx; curY = ly;
                        hasCurPoint = true;
                        pathPoints.Add((lx, ly));
                    }
                    break;

                case "c":
                    pathOps.Add(op);
                    if (op.Operands.Count >= 6 &&
                        TryReadNumber(op.Operands[0], out double cx1) &&
                        TryReadNumber(op.Operands[1], out double cy1) &&
                        TryReadNumber(op.Operands[2], out double cx2) &&
                        TryReadNumber(op.Operands[3], out double cy2) &&
                        TryReadNumber(op.Operands[4], out double cx3) &&
                        TryReadNumber(op.Operands[5], out double cy3))
                    {
                        if (hasCurPoint)
                        {
                            currentSubpath ??= [(curX, curY)];
                            FlattenCubicBezier(curX, curY, cx1, cy1, cx2, cy2, cx3, cy3, pathPoints, currentSubpath, pathSegments);
                        }
                        curX = cx3; curY = cy3;
                        hasCurPoint = true;
                    }
                    break;

                case "v":
                    pathOps.Add(op);
                    if (op.Operands.Count >= 4 &&
                        TryReadNumber(op.Operands[0], out double vx2) &&
                        TryReadNumber(op.Operands[1], out double vy2) &&
                        TryReadNumber(op.Operands[2], out double vx3) &&
                        TryReadNumber(op.Operands[3], out double vy3))
                    {
                        if (hasCurPoint)
                        {
                            currentSubpath ??= [(curX, curY)];
                            FlattenCubicBezier(curX, curY, curX, curY, vx2, vy2, vx3, vy3, pathPoints, currentSubpath, pathSegments);
                        }
                        curX = vx3; curY = vy3;
                        hasCurPoint = true;
                    }
                    break;

                case "y":
                    pathOps.Add(op);
                    if (op.Operands.Count >= 4 &&
                        TryReadNumber(op.Operands[0], out double yx1) &&
                        TryReadNumber(op.Operands[1], out double yy1) &&
                        TryReadNumber(op.Operands[2], out double yx3) &&
                        TryReadNumber(op.Operands[3], out double yy3))
                    {
                        if (hasCurPoint)
                        {
                            currentSubpath ??= [(curX, curY)];
                            FlattenCubicBezier(curX, curY, yx1, yy1, yx3, yy3, yx3, yy3, pathPoints, currentSubpath, pathSegments);
                        }
                        curX = yx3; curY = yy3;
                        hasCurPoint = true;
                    }
                    break;

                case "h":
                    pathOps.Add(op);
                    if (hasCurPoint)
                    {
                        pathSegments.Add(new PathSegment(curX, curY, startX, startY));
                        curX = startX; curY = startY;
                    }
                    if (currentSubpath is { Count: > 0 })
                    {
                        subpaths.Add(currentSubpath);
                        currentSubpath = null;
                    }
                    break;

                case "re":
                    pathOps.Add(op);
                    if (op.Operands.Count >= 4 &&
                        TryReadNumber(op.Operands[0], out double rx) &&
                        TryReadNumber(op.Operands[1], out double ry) &&
                        TryReadNumber(op.Operands[2], out double rw) &&
                        TryReadNumber(op.Operands[3], out double rh))
                    {
                        if (currentSubpath is { Count: > 0 })
                        {
                            subpaths.Add(currentSubpath);
                            currentSubpath = null;
                        }
                        double rx2 = rx + rw;
                        double ry2 = ry + rh;
                        subpaths.Add([(rx, ry), (rx2, ry), (rx2, ry2), (rx, ry2)]);
                        pathPoints.Add((rx, ry));
                        pathPoints.Add((rx2, ry));
                        pathPoints.Add((rx2, ry2));
                        pathPoints.Add((rx, ry2));
                        pathSegments.Add(new PathSegment(rx, ry, rx2, ry));
                        pathSegments.Add(new PathSegment(rx2, ry, rx2, ry2));
                        pathSegments.Add(new PathSegment(rx2, ry2, rx, ry2));
                        pathSegments.Add(new PathSegment(rx, ry2, rx, ry));
                        curX = rx; curY = ry;
                        startX = rx; startY = ry;
                        hasCurPoint = true;
                    }
                    break;

                case "W":
                case "W*":
                    pathOps.Add(op);
                    pathHasClip = true;
                    break;

                case "n":
                    FlushPathVerbatim();
                    filtered.Add(op);
                    break;

                case "S":
                case "s":
                {
                    if (name == "s" && hasCurPoint)
                    {
                        pathSegments.Add(new PathSegment(curX, curY, startX, startY));
                    }

                    bool stripStroke = stripNonTextContent &&
                        StrokePathIntersectsRedactions(pathSegments, pathPoints, gs.Ctm, gs.LineWidth, pageBox, pageRotate, normRedactions);

                    if (stripStroke)
                    {
                        modified = true;
                        if (pathHasClip)
                        {
                            foreach (var pOp in pathOps) filtered.Add(pOp);
                            filtered.Add(OpCodes.OperatorFromName("n"));
                        }
                        ResetPath();
                    }
                    else
                    {
                        FlushPathVerbatim();
                        filtered.Add(op);
                    }
                    break;
                }

                case "f":
                case "F":
                case "f*":
                case "B":
                case "B*":
                case "b":
                case "b*":
                {
                    if ((name == "b" || name == "b*") && hasCurPoint)
                    {
                        pathSegments.Add(new PathSegment(curX, curY, startX, startY));
                    }
                    if (currentSubpath is { Count: > 0 })
                    {
                        subpaths.Add(currentSubpath);
                        currentSubpath = null;
                    }

                    bool useEvenOdd = name.EndsWith('*');
                    bool checkStroke = name is "B" or "B*" or "b" or "b*";
                    bool stripFill = stripNonTextContent &&
                        ((subpaths.Count > 0 && FilledPathIntersectsRedactions(subpaths, gs.Ctm, useEvenOdd, pageBox, pageRotate, normRedactions)) ||
                         (checkStroke && StrokePathIntersectsRedactions(pathSegments, pathPoints, gs.Ctm, gs.LineWidth, pageBox, pageRotate, normRedactions)));

                    if (stripFill)
                    {
                        modified = true;
                        if (pathHasClip)
                        {
                            foreach (var pOp in pathOps) filtered.Add(pOp);
                            filtered.Add(OpCodes.OperatorFromName("n"));
                        }
                        ResetPath();
                    }
                    else
                    {
                        FlushPathVerbatim();
                        filtered.Add(op);
                    }
                    break;
                }

                default:
                    FlushPathVerbatim();
                    filtered.Add(op);
                    break;
            }
        }

        FlushPathVerbatim();
        return new SequenceFilterResult
        {
            Sequence = filtered,
            Modified = modified,
            RemappedXObjects = remappedXObjects,
            KeptInlineImages = keptInlineImages
        };
    }

    private sealed class CStringFilterResult
    {
        public bool AnyRemoved { get; init; }
        public bool AnyKept { get; init; }
        public double TotalAdvance { get; init; }
        public CArray? TjArray { get; init; }
    }

    private static CStringFilterResult FilterCString(
        CString cStr,
        Matrix2D combined,
        StripGState gs,
        PdfFontMetrics metrics,
        bool fontKnown,
        PdfRect pageBox,
        int pageRotate,
        IReadOnlyList<PdfRect> normRedactions)
    {
        string text = cStr.Value ?? string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            return new CStringFilterResult
            {
                AnyRemoved = false,
                AnyKept = false,
                TotalAdvance = 0.0,
                TjArray = null
            };
        }

        bool isTwoByte = metrics.IsTwoByte && text.Length >= 2 && text.Length % 2 == 0;
        if (!fontKnown && !isTwoByte && text.Length >= 2 && text.Length % 2 == 0)
        {
            if (cStr.CStringType == CStringType.HexString)
            {
                isTwoByte = true;
            }
            else
            {
                int evenZeros = 0;
                int pairs = text.Length / 2;
                for (int p = 0; p < pairs; p++)
                {
                    if (text[p * 2] == '\0') evenZeros++;
                }
                if (evenZeros * 2 >= pairs) isTwoByte = true;
            }
        }

        int stride = isTwoByte ? 2 : 1;
        int glyphCount = text.Length / stride;
        if (glyphCount == 0)
        {
            return new CStringFilterResult
            {
                AnyRemoved = false,
                AnyKept = false,
                TotalAdvance = 0.0,
                TjArray = null
            };
        }

        double absFs = Math.Abs(gs.FontSize) > 0 ? Math.Abs(gs.FontSize) : 12.0;
        double fsSign = gs.FontSize < 0 ? -1.0 : 1.0;
        double hScaleRatio = gs.HorizontalScale / 100.0;

        double xOffset = 0.0;
        var keptRun = new List<char>(text.Length);
        var tjArray = new CArray();
        double pendingSkipAdv = 0.0;
        bool anyRemoved = false;
        bool anyKept = false;

        double tjDenom = fsSign * absFs * (Math.Abs(hScaleRatio) > 1e-9 ? hScaleRatio : 1.0);

        void FlushSkip()
        {
            if (Math.Abs(pendingSkipAdv) > 1e-6)
            {
                double tjNum = -(pendingSkipAdv * 1000.0) / tjDenom;
                tjArray.Add(new CReal { Value = Math.Round(tjNum, 3) });
                pendingSkipAdv = 0.0;
            }
        }

        void FlushKeptRun()
        {
            if (keptRun.Count > 0)
            {
                tjArray.Add(new CString
                {
                    Value = new string([.. keptRun]),
                    CStringType = CStringType.String
                });
                keptRun.Clear();
            }
        }

        for (int g = 0; g < glyphCount; g++)
        {
            int code = stride == 2
                ? (((byte)text[g * 2]) << 8) | (byte)text[g * 2 + 1]
                : (byte)text[g];

            double adv = metrics.GetAdvanceTextSpace(code, absFs, gs.CharSpacing, gs.WordSpacing, hScaleRatio, fsSign);
            double x0 = xOffset;
            double x1 = xOffset + adv;
            double y0 = -absFs * 0.2 * fsSign;
            double y1 = absFs * 0.85 * fsSign;

            var charBox = TransformTextRectToDisplayBox(x0, y0, x1, y1, combined, pageBox, pageRotate);
            bool hit = GlyphIntersectsAny(charBox, normRedactions);

            if (hit)
            {
                anyRemoved = true;
                FlushKeptRun();
                pendingSkipAdv += adv;
            }
            else
            {
                anyKept = true;
                FlushSkip();
                for (int k = 0; k < stride; k++)
                {
                    keptRun.Add(text[g * stride + k]);
                }
            }

            xOffset += adv;
        }

        if (!anyRemoved)
        {
            return new CStringFilterResult
            {
                AnyRemoved = false,
                AnyKept = true,
                TotalAdvance = xOffset,
                TjArray = null
            };
        }

        FlushKeptRun();
        FlushSkip();

        return new CStringFilterResult
        {
            AnyRemoved = true,
            AnyKept = anyKept,
            TotalAdvance = xOffset,
            TjArray = tjArray
        };
    }


    private static Matrix2D ReadPdfArrayMatrix(PdfArray? arr)
    {
        if (arr is null || arr.Elements.Count < 6) return Matrix2D.Identity;
        if (TryGetPdfNum(arr.Elements[0], out double a) &&
            TryGetPdfNum(arr.Elements[1], out double b) &&
            TryGetPdfNum(arr.Elements[2], out double c) &&
            TryGetPdfNum(arr.Elements[3], out double d) &&
            TryGetPdfNum(arr.Elements[4], out double e) &&
            TryGetPdfNum(arr.Elements[5], out double f))
        {
            return new Matrix2D(a, b, c, d, e, f);
        }
        return Matrix2D.Identity;
    }

    private static bool TryReadPdfRectArray(PdfArray? arr, out PdfRect rect)
    {
        if (arr is not null && arr.Elements.Count >= 4 &&
            TryGetPdfNum(arr.Elements[0], out double x1) &&
            TryGetPdfNum(arr.Elements[1], out double y1) &&
            TryGetPdfNum(arr.Elements[2], out double x2) &&
            TryGetPdfNum(arr.Elements[3], out double y2))
        {
            rect = new PdfRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
            return true;
        }
        rect = new PdfRect(0, 0, 0, 0);
        return false;
    }

    private static bool TryGetPdfNum(PdfItem? item, out double val)
    {
        if (item is PdfReference r) item = r.Value;
        switch (item)
        {
            case PdfInteger pi:
                val = pi.Value;
                return true;
            case PdfReal pr:
                val = pr.Value;
                return true;
            default:
                val = 0;
                return false;
        }
    }

    private static (double X, double Y) ToDisplayPoint(double px, double py, PdfRect pageBox, int pageRotate)
    {
        double w = pageBox.Right - pageBox.Left;
        double h = pageBox.Bottom - pageBox.Top;
        double rx = px - pageBox.Left;
        double ry = py - pageBox.Top;

        return pageRotate switch
        {
            90 => (ry, rx),
            180 => (w - rx, ry),
            270 => (h - ry, w - rx),
            _ => (rx, h - ry)
        };
    }

    private static PdfRect TransformCornersToDisplayBox(
        ReadOnlySpan<(double X, double Y)> userCorners,
        Matrix2D matrix,
        PdfRect pageBox,
        int pageRotate)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;

        foreach (var (ux, uy) in userCorners)
        {
            var (px, py) = matrix.Transform(ux, uy);
            var (dx, dy) = ToDisplayPoint(px, py, pageBox, pageRotate);
            if (dx < minX) minX = dx;
            if (dy < minY) minY = dy;
            if (dx > maxX) maxX = dx;
            if (dy > maxY) maxY = dy;
        }

        return new PdfRect(minX, minY, maxX, maxY);
    }

    private static PdfRect TransformTextRectToDisplayBox(
        double x0, double y0, double x1, double y1,
        Matrix2D combined,
        PdfRect pageBox,
        int pageRotate)
    {
        Span<(double X, double Y)> corners = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
        return TransformCornersToDisplayBox(corners, combined, pageBox, pageRotate);
    }

    private static PdfRect TransformUnitSquareToDisplayBox(Matrix2D ctm, PdfRect pageBox, int pageRotate)
    {
        Span<(double X, double Y)> corners = [(0, 0), (1, 0), (1, 1), (0, 1)];
        return TransformCornersToDisplayBox(corners, ctm, pageBox, pageRotate);
    }

    private static PdfRect TransformPdfRectToDisplayBox(PdfRect rect, Matrix2D matrix, PdfRect pageBox, int pageRotate)
    {
        Span<(double X, double Y)> corners =
        [
            (rect.Left, rect.Top),
            (rect.Right, rect.Top),
            (rect.Right, rect.Bottom),
            (rect.Left, rect.Bottom)
        ];
        return TransformCornersToDisplayBox(corners, matrix, pageBox, pageRotate);
    }

    private static void FlattenCubicBezier(
        double x0, double y0,
        double x1, double y1,
        double x2, double y2,
        double x3, double y3,
        List<(double X, double Y)> points,
        List<(double X, double Y)> subpath,
        List<PathSegment> segments)
    {
        const int steps = 8;
        double prevX = x0, prevY = y0;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            double mt = 1.0 - t;
            double nx = (mt * mt * mt * x0) + (3 * mt * mt * t * x1) + (3 * mt * t * t * x2) + (t * t * t * x3);
            double ny = (mt * mt * mt * y0) + (3 * mt * mt * t * y1) + (3 * mt * t * t * y2) + (t * t * t * y3);
            segments.Add(new PathSegment(prevX, prevY, nx, ny));
            points.Add((nx, ny));
            subpath.Add((nx, ny));
            prevX = nx;
            prevY = ny;
        }
    }

    private static bool StrokePathIntersectsRedactions(
        List<PathSegment> segments,
        List<(double X, double Y)> points,
        Matrix2D ctm,
        double lineWidth,
        PdfRect pageBox,
        int pageRotate,
        IReadOnlyList<PdfRect> redactions)
    {
        double scale = Math.Max(
            Math.Sqrt(ctm.A * ctm.A + ctm.B * ctm.B),
            Math.Sqrt(ctm.C * ctm.C + ctm.D * ctm.D));
        double expand = Math.Max(0.5, lineWidth * scale * 0.5);

        if (segments.Count == 0)
        {
            if (points.Count == 0) return false;
            foreach (var (px, py) in points)
            {
                var (tx, ty) = ctm.Transform(px, py);
                var (dx, dy) = ToDisplayPoint(tx, ty, pageBox, pageRotate);
                var dotBox = new PdfRect(dx - expand, dy - expand, dx + expand, dy + expand);
                if (IntersectsAny(dotBox, redactions)) return true;
            }
            return false;
        }

        foreach (var seg in segments)
        {
            var (tx1, ty1) = ctm.Transform(seg.X1, seg.Y1);
            var (tx2, ty2) = ctm.Transform(seg.X2, seg.Y2);
            var (dx1, dy1) = ToDisplayPoint(tx1, ty1, pageBox, pageRotate);
            var (dx2, dy2) = ToDisplayPoint(tx2, ty2, pageBox, pageRotate);

            foreach (var r in redactions)
            {
                var expanded = new PdfRect(r.Left - expand, r.Top - expand, r.Right + expand, r.Bottom + expand);
                if (SegmentIntersectsRect(dx1, dy1, dx2, dy2, expanded))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool FilledPathIntersectsRedactions(
        List<List<(double X, double Y)>> subpaths,
        Matrix2D ctm,
        bool useEvenOdd,
        PdfRect pageBox,
        int pageRotate,
        IReadOnlyList<PdfRect> redactions)
    {
        if (subpaths.Count == 0) return false;

        var displaySubpaths = new List<List<(double X, double Y)>>(subpaths.Count);
        foreach (var sp in subpaths)
        {
            if (sp.Count == 0) continue;
            var transformed = new List<(double X, double Y)>(sp.Count);
            foreach (var (px, py) in sp)
            {
                var (tx, ty) = ctm.Transform(px, py);
                transformed.Add(ToDisplayPoint(tx, ty, pageBox, pageRotate));
            }
            displaySubpaths.Add(transformed);
        }

        if (displaySubpaths.Count == 0) return false;

        foreach (var r in redactions)
        {
            foreach (var poly in displaySubpaths)
            {
                foreach (var (vx, vy) in poly)
                {
                    if (vx >= r.Left && vx <= r.Right && vy >= r.Top && vy <= r.Bottom)
                    {
                        return true;
                    }
                }

                if (poly.Count >= 2)
                {
                    int edgeCount = poly.Count >= 3 ? poly.Count : poly.Count - 1;
                    for (int i = 0; i < edgeCount; i++)
                    {
                        var p1 = poly[i];
                        var p2 = poly[(i + 1) % poly.Count];
                        if (SegmentIntersectsRect(p1.X, p1.Y, p2.X, p2.Y, r))
                        {
                            return true;
                        }
                    }
                }
            }

            double cx = (r.Left + r.Right) * 0.5;
            double cy = (r.Top + r.Bottom) * 0.5;
            if (IsPointFilled(cx, cy, displaySubpaths, useEvenOdd))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPointFilled(
        double px,
        double py,
        List<List<(double X, double Y)>> polys,
        bool useEvenOdd)
    {
        bool insideEvenOdd = false;
        int winding = 0;

        foreach (var poly in polys)
        {
            if (poly.Count < 3) continue;
            for (int i = 0; i < poly.Count; i++)
            {
                var (x1, y1) = poly[i];
                var (x2, y2) = poly[(i + 1) % poly.Count];
                if ((y1 > py) == (y2 > py)) continue;

                double xIntersect = x1 + ((py - y1) * (x2 - x1)) / (y2 - y1);
                if (px < xIntersect)
                {
                    if (useEvenOdd)
                    {
                        insideEvenOdd = !insideEvenOdd;
                    }
                    else
                    {
                        winding += y2 > y1 ? 1 : -1;
                    }
                }
            }
        }

        return useEvenOdd ? insideEvenOdd : winding != 0;
    }

    private static bool SegmentIntersectsRect(double x1, double y1, double x2, double y2, PdfRect r)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double t0 = 0.0, t1 = 1.0;

        static bool Clip(double p, double q, ref double t0, ref double t1)
        {
            if (Math.Abs(p) < 1e-12) return q >= 0.0;
            double t = q / p;
            if (p < 0.0)
            {
                if (t > t1) return false;
                if (t > t0) t0 = t;
            }
            else
            {
                if (t < t0) return false;
                if (t < t1) t1 = t;
            }
            return true;
        }

        if (!Clip(-dx, x1 - r.Left, ref t0, ref t1)) return false;
        if (!Clip(dx, r.Right - x1, ref t0, ref t1)) return false;
        if (!Clip(-dy, y1 - r.Top, ref t0, ref t1)) return false;
        if (!Clip(dy, r.Bottom - y1, ref t0, ref t1)) return false;
        return t0 <= t1;
    }

    private static bool GlyphIntersectsAny(PdfRect charBox, IReadOnlyList<PdfRect> redactions)
    {
        double cw = charBox.Right - charBox.Left;
        double ch = charBox.Bottom - charBox.Top;
        double cx = (charBox.Left + charBox.Right) * 0.5;
        double cy = (charBox.Top + charBox.Bottom) * 0.5;

        foreach (var r in redactions)
        {
            if (charBox.Right < r.Left || charBox.Left > r.Right ||
                charBox.Bottom < r.Top || charBox.Top > r.Bottom)
            {
                continue;
            }

            if (cx >= r.Left && cx <= r.Right && cy >= r.Top && cy <= r.Bottom)
            {
                return true;
            }

            double ox = Math.Min(charBox.Right, r.Right) - Math.Max(charBox.Left, r.Left);
            double oy = Math.Min(charBox.Bottom, r.Bottom) - Math.Max(charBox.Top, r.Top);
            bool xHit = cw <= 1e-3 || ox > cw * 0.25;
            bool yHit = ch <= 1e-3 || oy > ch * 0.25;
            if (xHit && yHit)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IntersectsAny(PdfRect box, IReadOnlyList<PdfRect> redactions)
    {
        foreach (var r in redactions)
        {
            if (box.Right >= r.Left && box.Left <= r.Right &&
                box.Bottom >= r.Top && box.Top <= r.Bottom)
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryReadMatrix(CSequence operands, out Matrix2D matrix)
    {
        if (operands.Count >= 6 &&
            TryReadNumber(operands[0], out double a) &&
            TryReadNumber(operands[1], out double b) &&
            TryReadNumber(operands[2], out double c) &&
            TryReadNumber(operands[3], out double d) &&
            TryReadNumber(operands[4], out double e) &&
            TryReadNumber(operands[5], out double f))
        {
            matrix = new Matrix2D(a, b, c, d, e, f);
            return true;
        }
        matrix = Matrix2D.Identity;
        return false;
    }

    private static bool TryReadNumber(CObject obj, out double value)
    {
        switch (obj)
        {
            case CReal r:
                value = r.Value;
                return true;
            case CInteger i:
                value = i.Value;
                return true;
            default:
                value = 0;
                return false;
        }
    }

}
