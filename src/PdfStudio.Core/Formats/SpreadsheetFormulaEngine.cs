using System.Globalization;
using System.Text;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Deterministic recursive-descent Excel formula evaluator supporting arithmetic, ranges, cross-sheet refs,
/// core functions (SUM, AVERAGE, COUNT, COUNTA, MIN, MAX, IF, ROUND, ABS, CONCAT, CONCATENATE, LEN, VLOOKUP),
/// and cycle protection.
/// </summary>
public static class SpreadsheetFormulaEngine
{
    private enum TokenKind { Number, String, Bool, Ident, CellRef, SheetPrefix, Colon, Comma, LParen, RParen, Op, End }
    private sealed record Token(TokenKind Kind, string Text);

    private readonly struct EvalValue
    {
        public double? Number { get; init; }
        public string Text { get; init; }
        public bool? Boolean { get; init; }
        public string? Error { get; init; }
        public bool IsError => Error is not null;

        public static EvalValue FromNumber(double n) =>
            double.IsNaN(n) || double.IsInfinity(n) ? FromError("#NUM!") : new EvalValue { Number = n, Text = n.ToString(CultureInfo.InvariantCulture) };
        public static EvalValue FromString(string s) => new() { Text = s ?? string.Empty };
        public static EvalValue FromBool(bool b) => new() { Boolean = b, Text = b ? "TRUE" : "FALSE", Number = b ? 1 : 0 };
        public static EvalValue FromError(string err) => new() { Error = err, Text = err };

        public bool TryGetNumber(out double num)
        {
            if (Number.HasValue) { num = Number.Value; return true; }
            if (Boolean.HasValue) { num = Boolean.Value ? 1 : 0; return true; }
            if (!string.IsNullOrWhiteSpace(Text) &&
                double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            {
                num = parsed;
                return true;
            }
            num = 0;
            return false;
        }
    }

    public static string EvaluateFormula(
        SpreadsheetWorkbookData workbook,
        int sheetIndex,
        string formulaExpression,
        HashSet<(int Sheet, int Row, int Col)>? visiting = null)
    {
        string expr = (formulaExpression ?? string.Empty).Trim();
        if (expr.StartsWith('=')) expr = expr[1..];
        if (expr.Length == 0) return string.Empty;

        var tokens = Tokenize(expr);
        var parser = new Parser(workbook, sheetIndex, tokens, visiting ?? []);
        var result = parser.ParseExpression();
        if (result.IsError) return result.Error!;
        if (result.Boolean.HasValue) return result.Boolean.Value ? "TRUE" : "FALSE";
        if (result.Number.HasValue) return FormatNumber(result.Number.Value);
        return result.Text ?? string.Empty;
    }

    public static void RecalculateWorkbook(SpreadsheetWorkbookData workbook, bool onlyMissingValues = false)
    {
        for (int s = 0; s < workbook.Sheets.Count; s++)
        {
            var sheet = workbook.Sheets[s];
            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                var row = sheet.Rows[r];
                for (int c = 0; c < row.Count; c++)
                {
                    var meta = sheet.GetCellMetadata(r, c);
                    if (string.IsNullOrWhiteSpace(meta?.FormulaText)) continue;
                    if (onlyMissingValues &&
                        !string.IsNullOrWhiteSpace(row[c]) &&
                        !row[c].TrimStart().StartsWith('='))
                    {
                        continue;
                    }

                    var visiting = new HashSet<(int, int, int)> { (s, r, c) };
                    string evaluated = EvaluateFormula(workbook, s, meta.FormulaText!, visiting);
                    row[c] = evaluated;
                    meta.OriginalRawValue = evaluated;
                }
            }
        }
    }

    private static string FormatNumber(double n)
    {
        if (Math.Abs(n) < 1e-12) return "0";
        if (Math.Abs(n - Math.Round(n)) < 1e-9 && Math.Abs(n) < 1e15)
            return Math.Round(n).ToString("0", CultureInfo.InvariantCulture);
        return n.ToString("G12", CultureInfo.InvariantCulture);
    }

    private static List<Token> Tokenize(string expr)
    {
        var list = new List<Token>();
        int i = 0;
        while (i < expr.Length)
        {
            char c = expr[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < expr.Length)
                {
                    if (expr[i] == '"' && i + 1 < expr.Length && expr[i + 1] == '"') { sb.Append('"'); i += 2; }
                    else if (expr[i] == '"') { i++; break; }
                    else sb.Append(expr[i++]);
                }
                list.Add(new Token(TokenKind.String, sb.ToString()));
                continue;
            }

            if (c == '\'')
            {
                i++;
                var sb = new StringBuilder();
                while (i < expr.Length)
                {
                    if (expr[i] == '\'' && i + 1 < expr.Length && expr[i + 1] == '\'') { sb.Append('\''); i += 2; }
                    else if (expr[i] == '\'') { i++; break; }
                    else sb.Append(expr[i++]);
                }
                if (i < expr.Length && expr[i] == '!') { i++; list.Add(new Token(TokenKind.SheetPrefix, sb.ToString())); }
                else list.Add(new Token(TokenKind.Ident, sb.ToString()));
                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < expr.Length && char.IsAsciiDigit(expr[i + 1])))
            {
                int start = i;
                while (i < expr.Length && (char.IsAsciiDigit(expr[i]) || expr[i] == '.')) i++;
                if (i < expr.Length && (expr[i] is 'e' or 'E'))
                {
                    i++;
                    if (i < expr.Length && (expr[i] is '+' or '-')) i++;
                    while (i < expr.Length && char.IsAsciiDigit(expr[i])) i++;
                }
                list.Add(new Token(TokenKind.Number, expr[start..i]));
                continue;
            }

            if (c == ':') { list.Add(new Token(TokenKind.Colon, ":")); i++; continue; }
            if (c == ',') { list.Add(new Token(TokenKind.Comma, ",")); i++; continue; }
            if (c == '(') { list.Add(new Token(TokenKind.LParen, "(")); i++; continue; }
            if (c == ')') { list.Add(new Token(TokenKind.RParen, ")")); i++; continue; }

            if (c is '<' or '>')
            {
                if (i + 1 < expr.Length && (expr[i + 1] == '=' || (c == '<' && expr[i + 1] == '>')))
                {
                    list.Add(new Token(TokenKind.Op, expr.Substring(i, 2)));
                    i += 2;
                }
                else
                {
                    list.Add(new Token(TokenKind.Op, c.ToString()));
                    i++;
                }
                continue;
            }

            if (c is '+' or '-' or '*' or '/' or '^' or '&' or '=')
            {
                list.Add(new Token(TokenKind.Op, c.ToString()));
                i++;
                continue;
            }

            if (char.IsLetter(c) || c is '$' or '_')
            {
                int start = i;
                while (i < expr.Length && (char.IsLetterOrDigit(expr[i]) || expr[i] is '$' or '_' or '.')) i++;
                string text = expr[start..i];
                if (i < expr.Length && expr[i] == '!')
                {
                    i++;
                    list.Add(new Token(TokenKind.SheetPrefix, text));
                }
                else if (text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || text.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new Token(TokenKind.Bool, text));
                }
                else if (IsCellRef(text))
                {
                    list.Add(new Token(TokenKind.CellRef, text));
                }
                else
                {
                    list.Add(new Token(TokenKind.Ident, text));
                }
                continue;
            }

            i++;
        }
        list.Add(new Token(TokenKind.End, string.Empty));
        return list;
    }

    private static bool IsCellRef(string text)
    {
        int i = 0;
        if (i < text.Length && text[i] == '$') i++;
        int letters = 0;
        while (i < text.Length && char.IsAsciiLetter(text[i])) { i++; letters++; }
        if (letters == 0 || letters > 3) return false;
        if (i < text.Length && text[i] == '$') i++;
        int digits = 0;
        while (i < text.Length && char.IsAsciiDigit(text[i])) { i++; digits++; }
        return digits > 0 && i == text.Length;
    }

    private static bool TryParseCellCoords(string cellRef, out int row, out int col)
    {
        row = 0;
        col = 0;
        string clean = cellRef.Replace("$", string.Empty);
        int i = 0;
        while (i < clean.Length && char.IsAsciiLetter(clean[i]))
        {
            col = col * 26 + (char.ToUpperInvariant(clean[i]) - 'A' + 1);
            i++;
        }
        if (i == 0 || i >= clean.Length) return false;
        if (!int.TryParse(clean[i..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r1) || r1 <= 0)
            return false;
        row = r1 - 1;
        col -= 1;
        return row >= 0 && col >= 0;
    }

    private sealed class Parser(
        SpreadsheetWorkbookData workbook,
        int currentSheetIndex,
        List<Token> tokens,
        HashSet<(int Sheet, int Row, int Col)> visiting)
    {
        private int _pos;
        private Token Current => _pos < tokens.Count ? tokens[_pos] : tokens[^1];
        private Token Next() => tokens[Math.Min(_pos++, tokens.Count - 1)];

        public EvalValue ParseExpression() => ParseComparison();

        private EvalValue ParseComparison()
        {
            var left = ParseConcat();
            while (Current.Kind == TokenKind.Op && Current.Text is "=" or "<>" or "<" or "<=" or ">" or ">=")
            {
                string op = Next().Text;
                var right = ParseConcat();
                if (left.IsError) return left;
                if (right.IsError) return right;
                int cmp;
                if (left.TryGetNumber(out double ln) && right.TryGetNumber(out double rn))
                    cmp = ln.CompareTo(rn);
                else
                    cmp = string.Compare(left.Text, right.Text, StringComparison.OrdinalIgnoreCase);
                left = EvalValue.FromBool(op switch
                {
                    "=" => cmp == 0,
                    "<>" => cmp != 0,
                    "<" => cmp < 0,
                    "<=" => cmp <= 0,
                    ">" => cmp > 0,
                    _ => cmp >= 0
                });
            }
            return left;
        }

        private EvalValue ParseConcat()
        {
            var left = ParseAddSub();
            while (Current.Kind == TokenKind.Op && Current.Text == "&")
            {
                Next();
                var right = ParseAddSub();
                if (left.IsError) return left;
                if (right.IsError) return right;
                left = EvalValue.FromString(left.Text + right.Text);
            }
            return left;
        }

        private EvalValue ParseAddSub()
        {
            var left = ParseMulDiv();
            while (Current.Kind == TokenKind.Op && Current.Text is "+" or "-")
            {
                string op = Next().Text;
                var right = ParseMulDiv();
                if (left.IsError) return left;
                if (right.IsError) return right;
                if (!left.TryGetNumber(out double ln) || !right.TryGetNumber(out double rn))
                    return EvalValue.FromError("#VALUE!");
                left = EvalValue.FromNumber(op == "+" ? ln + rn : ln - rn);
            }
            return left;
        }

        private EvalValue ParseMulDiv()
        {
            var left = ParsePower();
            while (Current.Kind == TokenKind.Op && Current.Text is "*" or "/")
            {
                string op = Next().Text;
                var right = ParsePower();
                if (left.IsError) return left;
                if (right.IsError) return right;
                if (!left.TryGetNumber(out double ln) || !right.TryGetNumber(out double rn))
                    return EvalValue.FromError("#VALUE!");
                if (op == "/" && Math.Abs(rn) < double.Epsilon)
                    return EvalValue.FromError("#DIV/0!");
                left = EvalValue.FromNumber(op == "*" ? ln * rn : ln / rn);
            }
            return left;
        }

        private EvalValue ParsePower()
        {
            var left = ParseUnary();
            if (Current.Kind == TokenKind.Op && Current.Text == "^")
            {
                Next();
                var right = ParsePower();
                if (left.IsError) return left;
                if (right.IsError) return right;
                if (!left.TryGetNumber(out double ln) || !right.TryGetNumber(out double rn))
                    return EvalValue.FromError("#VALUE!");
                return EvalValue.FromNumber(Math.Pow(ln, rn));
            }
            return left;
        }

        private EvalValue ParseUnary()
        {
            if (Current.Kind == TokenKind.Op && Current.Text is "+" or "-")
            {
                string op = Next().Text;
                var inner = ParseUnary();
                if (inner.IsError) return inner;
                if (!inner.TryGetNumber(out double n)) return EvalValue.FromError("#VALUE!");
                return EvalValue.FromNumber(op == "-" ? -n : n);
            }
            return ParsePrimary();
        }

        private EvalValue ParsePrimary()
        {
            var tok = Current;
            if (tok.Kind == TokenKind.Number)
            {
                Next();
                return double.TryParse(tok.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                    ? EvalValue.FromNumber(n)
                    : EvalValue.FromError("#VALUE!");
            }
            if (tok.Kind == TokenKind.String) { Next(); return EvalValue.FromString(tok.Text); }
            if (tok.Kind == TokenKind.Bool) { Next(); return EvalValue.FromBool(tok.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase)); }
            if (tok.Kind == TokenKind.LParen)
            {
                Next();
                var val = ParseExpression();
                if (Current.Kind == TokenKind.RParen) Next();
                return val;
            }
            if (tok.Kind == TokenKind.SheetPrefix || tok.Kind == TokenKind.CellRef)
            {
                if (!TryReadSingleCell(out int sIdx, out int r, out int c))
                    return EvalValue.FromError("#REF!");
                return EvaluateCell(sIdx, r, c);
            }
            if (tok.Kind == TokenKind.Ident)
            {
                string fnName = Next().Text.ToUpperInvariant();
                if (Current.Kind != TokenKind.LParen) return EvalValue.FromError("#NAME?");
                Next(); // consume '('
                return EvaluateFunction(fnName);
            }
            return EvalValue.FromError("#VALUE!");
        }

        private bool TryReadSingleCell(out int sheetIdx, out int row, out int col)
        {
            sheetIdx = currentSheetIndex;
            row = 0;
            col = 0;
            if (Current.Kind == TokenKind.SheetPrefix)
            {
                string name = Next().Text;
                sheetIdx = workbook.Sheets.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
                if (sheetIdx < 0) return false;
            }
            if (Current.Kind != TokenKind.CellRef) return false;
            return TryParseCellCoords(Next().Text, out row, out col);
        }

        private bool TryReadRange(out int sheetIdx, out int r1, out int c1, out int r2, out int c2)
        {
            sheetIdx = currentSheetIndex;
            r1 = c1 = r2 = c2 = 0;
            int save = _pos;
            if (!TryReadSingleCell(out sheetIdx, out r1, out c1)) { _pos = save; return false; }
            if (Current.Kind != TokenKind.Colon) { _pos = save; return false; }
            Next();
            if (Current.Kind == TokenKind.SheetPrefix) Next(); // ignore duplicate sheet prefix in A1:Sheet1!B5
            if (Current.Kind != TokenKind.CellRef || !TryParseCellCoords(Next().Text, out r2, out c2))
            {
                _pos = save;
                return false;
            }
            if (r2 < r1) (r1, r2) = (r2, r1);
            if (c2 < c1) (c1, c2) = (c2, c1);
            return true;
        }

        private EvalValue EvaluateCell(int sIdx, int r, int c)
        {
            if (sIdx < 0 || sIdx >= workbook.Sheets.Count) return EvalValue.FromError("#REF!");
            var sheet = workbook.Sheets[sIdx];
            if (r < 0 || c < 0 || r >= sheet.Rows.Count || c >= sheet.Rows[r].Count)
                return EvalValue.FromString(string.Empty);

            var key = (sIdx, r, c);
            var meta = sheet.GetCellMetadata(r, c);
            if (!string.IsNullOrWhiteSpace(meta?.FormulaText))
            {
                if (!visiting.Add(key)) return EvalValue.FromError("#CYCLE!");
                try
                {
                    var res = new Parser(workbook, sIdx, Tokenize(meta.FormulaText!), visiting).ParseExpression();
                    return res;
                }
                finally { visiting.Remove(key); }
            }

            string raw = !string.IsNullOrWhiteSpace(meta?.OriginalRawValue) ? meta.OriginalRawValue : sheet.Rows[r][c];
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                return EvalValue.FromNumber(num);
            if (bool.TryParse(raw, out bool bVal))
                return EvalValue.FromBool(bVal);
            return EvalValue.FromString(sheet.Rows[r][c] ?? string.Empty);
        }

        private List<EvalValue> ReadArgValues(out bool hadError, out string? error)
        {
            hadError = false;
            error = null;
            var list = new List<EvalValue>();
            if (Current.Kind == TokenKind.RParen) { Next(); return list; }

            while (Current.Kind != TokenKind.End)
            {
                if (TryReadRange(out int sIdx, out int r1, out int c1, out int r2, out int c2))
                {
                    for (int r = r1; r <= r2; r++)
                    for (int c = c1; c <= c2; c++)
                    {
                        var v = EvaluateCell(sIdx, r, c);
                        if (v.IsError) { hadError = true; error = v.Error; }
                        list.Add(v);
                    }
                }
                else
                {
                    var v = ParseExpression();
                    if (v.IsError) { hadError = true; error = v.Error; }
                    list.Add(v);
                }

                if (Current.Kind == TokenKind.Comma) { Next(); continue; }
                if (Current.Kind == TokenKind.RParen) { Next(); break; }
                break;
            }
            return list;
        }

        private EvalValue EvaluateFunction(string name)
        {
            if (name == "IF")
            {
                var cond = ParseExpression();
                if (Current.Kind == TokenKind.Comma) Next();
                var trueExprStart = _pos;
                var trueVal = ParseExpression();
                EvalValue falseVal = EvalValue.FromBool(false);
                if (Current.Kind == TokenKind.Comma)
                {
                    Next();
                    falseVal = ParseExpression();
                }
                if (Current.Kind == TokenKind.RParen) Next();
                _ = trueExprStart;
                if (cond.IsError) return cond;
                bool isTrue = cond.Boolean ?? (cond.TryGetNumber(out double cn) ? Math.Abs(cn) > double.Epsilon : !string.IsNullOrEmpty(cond.Text));
                return isTrue ? trueVal : falseVal;
            }

            if (name == "VLOOKUP")
            {
                var lookup = ParseExpression();
                if (Current.Kind == TokenKind.Comma) Next();
                if (!TryReadRange(out int sIdx, out int r1, out int c1, out int r2, out int c2))
                    return EvalValue.FromError("#REF!");
                if (Current.Kind == TokenKind.Comma) Next();
                var colIdxVal = ParseExpression();
                bool exact = false;
                if (Current.Kind == TokenKind.Comma)
                {
                    Next();
                    var exactVal = ParseExpression();
                    exact = exactVal.Boolean == false || (exactVal.TryGetNumber(out double ev) && ev == 0);
                }
                if (Current.Kind == TokenKind.RParen) Next();
                if (lookup.IsError) return lookup;
                if (!colIdxVal.TryGetNumber(out double colD)) return EvalValue.FromError("#VALUE!");
                int colOffset = (int)Math.Round(colD) - 1;
                if (colOffset < 0 || c1 + colOffset > c2) return EvalValue.FromError("#REF!");

                int bestRow = -1;
                for (int r = r1; r <= r2; r++)
                {
                    var key = EvaluateCell(sIdx, r, c1);
                    if (key.TryGetNumber(out double kn) && lookup.TryGetNumber(out double ln))
                    {
                        if (Math.Abs(kn - ln) < 1e-9) return EvaluateCell(sIdx, r, c1 + colOffset);
                        if (!exact && kn <= ln) bestRow = r;
                    }
                    else if (string.Equals(key.Text, lookup.Text, StringComparison.OrdinalIgnoreCase))
                    {
                        return EvaluateCell(sIdx, r, c1 + colOffset);
                    }
                }
                return !exact && bestRow >= 0
                    ? EvaluateCell(sIdx, bestRow, c1 + colOffset)
                    : EvalValue.FromError("#N/A");
            }

            var args = ReadArgValues(out bool hasErr, out string? err);
            if (hasErr && name is not "COUNT" and not "COUNTA")
                return EvalValue.FromError(err!);

            return name switch
            {
                "SUM" => EvalValue.FromNumber(args.Sum(a => a.TryGetNumber(out double n) ? n : 0)),
                "AVERAGE" => Average(args),
                "COUNT" => EvalValue.FromNumber(args.Count(a => !a.IsError && a.Number.HasValue)),
                "COUNTA" => EvalValue.FromNumber(args.Count(a => !string.IsNullOrEmpty(a.Text))),
                "MIN" => MinMax(args, isMin: true),
                "MAX" => MinMax(args, isMin: false),
                "ROUND" => args.Count >= 1 && args[0].TryGetNumber(out double rv)
                    ? EvalValue.FromNumber(Math.Round(rv, args.Count >= 2 && args[1].TryGetNumber(out double rd) ? Math.Clamp((int)rd, 0, 12) : 0, MidpointRounding.AwayFromZero))
                    : EvalValue.FromError("#VALUE!"),
                "ABS" => args.Count >= 1 && args[0].TryGetNumber(out double av)
                    ? EvalValue.FromNumber(Math.Abs(av))
                    : EvalValue.FromError("#VALUE!"),
                "CONCAT" or "CONCATENATE" => EvalValue.FromString(string.Concat(args.Select(a => a.Text))),
                "LEN" => args.Count >= 1 ? EvalValue.FromNumber(args[0].Text.Length) : EvalValue.FromError("#VALUE!"),
                _ => EvalValue.FromError("#NAME?")
            };
        }

        private static EvalValue Average(List<EvalValue> args)
        {
            double sum = 0;
            int count = 0;
            foreach (var a in args)
            {
                if (a.TryGetNumber(out double n)) { sum += n; count++; }
            }
            return count == 0 ? EvalValue.FromError("#DIV/0!") : EvalValue.FromNumber(sum / count);
        }

        private static EvalValue MinMax(List<EvalValue> args, bool isMin)
        {
            double? best = null;
            foreach (var a in args)
            {
                if (a.TryGetNumber(out double n))
                    best = !best.HasValue ? n : (isMin ? Math.Min(best.Value, n) : Math.Max(best.Value, n));
            }
            return EvalValue.FromNumber(best ?? 0);
        }
    }
}
