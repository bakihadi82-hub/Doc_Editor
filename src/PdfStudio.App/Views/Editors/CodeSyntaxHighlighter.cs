using System.Xml;
using Avalonia.Media;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace PdfStudio.App.Views.Editors;

/// <summary>
/// Resolves AvaloniaEdit syntax highlighting definitions for built-in languages plus embedded
/// lightweight XSHD grammars for JSON, YAML, TOML, INI, TypeScript, Python, and SQL,
/// with automatic light and dark theme palettes.
/// </summary>
internal static class CodeSyntaxHighlighter
{
    private static readonly Dictionary<string, IHighlightingDefinition?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IHighlightingDefinition? Resolve(string extension, bool isDark = false)
    {
        string ext = (extension ?? string.Empty).Trim().ToLowerInvariant();
        string cacheKey = $"{ext}|{isDark}";
        if (Cache.TryGetValue(cacheKey, out var cached)) return cached;

        IHighlightingDefinition? def = null;
        string? xshd = ext switch
        {
            ".json" => isDark ? JsonDarkXshd : JsonXshd,
            ".yaml" or ".yml" => isDark ? YamlDarkXshd : YamlXshd,
            ".toml" or ".ini" => isDark ? IniTomlDarkXshd : IniTomlXshd,
            ".py" => isDark ? PythonDarkXshd : PythonXshd,
            ".sql" => isDark ? SqlDarkXshd : SqlXshd,
            ".ts" when HighlightingManager.Instance.GetDefinitionByExtension(".js") is null => isDark ? TsDarkXshd : TsXshd,
            _ => null
        };

        if (xshd is not null)
        {
            def = LoadXshd(xshd);
        }
        else
        {
            def = HighlightingManager.Instance.GetDefinitionByExtension(ext);
            if (def is null && ext == ".md")
                def = HighlightingManager.Instance.GetDefinition("MarkDown");
            if (def is null && ext is ".htm")
                def = HighlightingManager.Instance.GetDefinitionByExtension(".html") ?? HighlightingManager.Instance.GetDefinition("HTML");
            if (def is null && ext == ".ts")
                def = HighlightingManager.Instance.GetDefinitionByExtension(".js");

            if (def is not null && isDark)
            {
                def = CloneForDarkMode(def);
            }
        }

        Cache[cacheKey] = def;
        return def;
    }

    private static IHighlightingDefinition? LoadXshd(string xml)
    {
        using var sr = new StringReader(xml);
        using var xr = XmlReader.Create(sr);
        return HighlightingLoader.Load(xr, HighlightingManager.Instance);
    }

    private static IHighlightingDefinition CloneForDarkMode(IHighlightingDefinition source)
    {
        var colorMap = new Dictionary<HighlightingColor, HighlightingColor>();
        var ruleSetMap = new Dictionary<HighlightingRuleSet, HighlightingRuleSet>();

        HighlightingColor MapColor(HighlightingColor? c)
        {
            if (c is null) return new HighlightingColor();
            if (colorMap.TryGetValue(c, out var mapped)) return mapped;
            var clone = c.Clone();
            if (clone.Foreground?.GetColor(null) is { } fg)
            {
                double lum = 0.2126 * fg.R + 0.7152 * fg.G + 0.0722 * fg.B;
                if (lum < 145.0)
                {
                    double t = Math.Clamp((188.0 - lum) / 210.0, 0.25, 0.72);
                    byte r = (byte)Math.Clamp(Math.Round(fg.R + (235 - fg.R) * t), 0, 255);
                    byte g = (byte)Math.Clamp(Math.Round(fg.G + (238 - fg.G) * t), 0, 255);
                    byte b = (byte)Math.Clamp(Math.Round(fg.B + (248 - fg.B) * t), 0, 255);
                    clone.Foreground = new SimpleHighlightingBrush(Color.FromArgb(fg.A, r, g, b));
                }
            }
            if (clone.Background?.GetColor(null) is { } bg)
            {
                double lum = 0.2126 * bg.R + 0.7152 * bg.G + 0.0722 * bg.B;
                if (lum > 180.0)
                {
                    clone.Background = new SimpleHighlightingBrush(Color.FromArgb(Math.Min(bg.A, (byte)64), 0x89, 0x90, 0xB8));
                }
            }
            colorMap[c] = clone;
            return clone;
        }

        HighlightingRuleSet MapRuleSet(HighlightingRuleSet src)
        {
            if (ruleSetMap.TryGetValue(src, out var existing)) return existing;
            var copy = new HighlightingRuleSet { Name = src.Name };
            ruleSetMap[src] = copy;

            foreach (var r in src.Rules)
            {
                copy.Rules.Add(new HighlightingRule
                {
                    Regex = r.Regex,
                    Color = r.Color is not null ? MapColor(r.Color) : null
                });
            }

            foreach (var s in src.Spans)
            {
                copy.Spans.Add(new HighlightingSpan
                {
                    StartExpression = s.StartExpression,
                    EndExpression = s.EndExpression,
                    SpanColorIncludesStart = s.SpanColorIncludesStart,
                    SpanColorIncludesEnd = s.SpanColorIncludesEnd,
                    SpanColor = s.SpanColor is not null ? MapColor(s.SpanColor) : null,
                    StartColor = s.StartColor is not null ? MapColor(s.StartColor) : null,
                    EndColor = s.EndColor is not null ? MapColor(s.EndColor) : null,
                    RuleSet = s.RuleSet is not null ? MapRuleSet(s.RuleSet) : null
                });
            }

            return copy;
        }

        var namedColors = source.NamedHighlightingColors.Select(MapColor).ToList();
        var mainRuleSet = MapRuleSet(source.MainRuleSet);
        return new DarkHighlightingDefinition(source.Name + "_Dark", mainRuleSet, namedColors, source);
    }

    private sealed class DarkHighlightingDefinition(
        string name,
        HighlightingRuleSet mainRuleSet,
        IReadOnlyList<HighlightingColor> namedColors,
        IHighlightingDefinition fallback) : IHighlightingDefinition
    {
        public string Name => name;
        public HighlightingRuleSet MainRuleSet => mainRuleSet;
        public IEnumerable<HighlightingColor> NamedHighlightingColors => namedColors;
        public IDictionary<string, string> Properties => fallback.Properties;

        public HighlightingColor? GetNamedColor(string colorName) =>
            namedColors.FirstOrDefault(c => string.Equals(c.Name, colorName, StringComparison.Ordinal));

        public HighlightingRuleSet? GetNamedRuleSet(string ruleSetName) =>
            fallback.GetNamedRuleSet(ruleSetName);
    }

    private const string JsonXshd = """
        <SyntaxDefinition name="JSON" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="String" foreground="#0451A5" />
          <Color name="Number" foreground="#098658" />
          <Color name="Bool" foreground="#0000FF" fontWeight="bold" />
          <RuleSet>
            <Span color="String"><Begin>"</Begin><End>"</End><RuleSet><Span begin="\\" end="." /></RuleSet></Span>
            <Keywords color="Bool"><Word>true</Word><Word>false</Word><Word>null</Word></Keywords>
            <Rule color="Number">\b-?\d+(\.\d+)?([eE][+-]?\d+)?\b</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string JsonDarkXshd = """
        <SyntaxDefinition name="JSON_Dark" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="String" foreground="#9CDCFE" />
          <Color name="Number" foreground="#B5CEA8" />
          <Color name="Bool" foreground="#96B8FF" fontWeight="bold" />
          <RuleSet>
            <Span color="String"><Begin>"</Begin><End>"</End><RuleSet><Span begin="\\" end="." /></RuleSet></Span>
            <Keywords color="Bool"><Word>true</Word><Word>false</Word><Word>null</Word></Keywords>
            <Rule color="Number">\b-?\d+(\.\d+)?([eE][+-]?\d+)?\b</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string YamlXshd = """
        <SyntaxDefinition name="YAML" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#008000" />
          <Color name="Key" foreground="#0451A5" fontWeight="bold" />
          <Color name="String" foreground="#A31515" />
          <RuleSet>
            <Span color="Comment" begin="#" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Rule color="Key">^\s*[\w\-\.]+(?=\s*:)</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string YamlDarkXshd = """
        <SyntaxDefinition name="YAML_Dark" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#7EC699" />
          <Color name="Key" foreground="#9CDCFE" fontWeight="bold" />
          <Color name="String" foreground="#F2B495" />
          <RuleSet>
            <Span color="Comment" begin="#" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Rule color="Key">^\s*[\w\-\.]+(?=\s*:)</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string IniTomlXshd = """
        <SyntaxDefinition name="INI" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#008000" />
          <Color name="Section" foreground="#795E26" fontWeight="bold" />
          <Color name="Key" foreground="#0451A5" />
          <Color name="String" foreground="#A31515" />
          <RuleSet>
            <Span color="Comment" begin="#" />
            <Span color="Comment" begin=";" />
            <Span color="Section" begin="^\s*\[" end="\]" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Rule color="Key">^\s*[\w\-\.]+(?=\s*=)</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string IniTomlDarkXshd = """
        <SyntaxDefinition name="INI_Dark" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#7EC699" />
          <Color name="Section" foreground="#F0D98E" fontWeight="bold" />
          <Color name="Key" foreground="#9CDCFE" />
          <Color name="String" foreground="#F2B495" />
          <RuleSet>
            <Span color="Comment" begin="#" />
            <Span color="Comment" begin=";" />
            <Span color="Section" begin="^\s*\[" end="\]" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Rule color="Key">^\s*[\w\-\.]+(?=\s*=)</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string PythonXshd = """
        <SyntaxDefinition name="Python" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#008000" />
          <Color name="Keyword" foreground="#0000FF" fontWeight="bold" />
          <Color name="String" foreground="#A31515" />
          <RuleSet>
            <Span color="Comment" begin="#" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Keywords color="Keyword">
              <Word>def</Word><Word>class</Word><Word>import</Word><Word>from</Word><Word>return</Word>
              <Word>if</Word><Word>elif</Word><Word>else</Word><Word>for</Word><Word>while</Word>
              <Word>try</Word><Word>except</Word><Word>finally</Word><Word>with</Word><Word>as</Word>
              <Word>True</Word><Word>False</Word><Word>None</Word><Word>and</Word><Word>or</Word><Word>not</Word>
            </Keywords>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string PythonDarkXshd = """
        <SyntaxDefinition name="Python_Dark" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#7EC699" />
          <Color name="Keyword" foreground="#96B8FF" fontWeight="bold" />
          <Color name="String" foreground="#F2B495" />
          <RuleSet>
            <Span color="Comment" begin="#" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Keywords color="Keyword">
              <Word>def</Word><Word>class</Word><Word>import</Word><Word>from</Word><Word>return</Word>
              <Word>if</Word><Word>elif</Word><Word>else</Word><Word>for</Word><Word>while</Word>
              <Word>try</Word><Word>except</Word><Word>finally</Word><Word>with</Word><Word>as</Word>
              <Word>True</Word><Word>False</Word><Word>None</Word><Word>and</Word><Word>or</Word><Word>not</Word>
            </Keywords>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string SqlXshd = """
        <SyntaxDefinition name="SQL" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#008000" />
          <Color name="Keyword" foreground="#0000FF" fontWeight="bold" />
          <Color name="String" foreground="#A31515" />
          <RuleSet ignoreCase="true">
            <Span color="Comment" begin="--" />
            <Span color="Comment" multiline="true" begin="/\*" end="\*/" />
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Keywords color="Keyword">
              <Word>SELECT</Word><Word>FROM</Word><Word>WHERE</Word><Word>JOIN</Word><Word>INNER</Word><Word>LEFT</Word>
              <Word>INSERT</Word><Word>INTO</Word><Word>VALUES</Word><Word>UPDATE</Word><Word>SET</Word><Word>DELETE</Word>
              <Word>CREATE</Word><Word>TABLE</Word><Word>ORDER</Word><Word>BY</Word><Word>GROUP</Word><Word>HAVING</Word>
              <Word>AND</Word><Word>OR</Word><Word>NOT</Word><Word>NULL</Word><Word>AS</Word><Word>ON</Word>
            </Keywords>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string SqlDarkXshd = """
        <SyntaxDefinition name="SQL_Dark" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#7EC699" />
          <Color name="Keyword" foreground="#96B8FF" fontWeight="bold" />
          <Color name="String" foreground="#F2B495" />
          <RuleSet ignoreCase="true">
            <Span color="Comment" begin="--" />
            <Span color="Comment" multiline="true" begin="/\*" end="\*/" />
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Keywords color="Keyword">
              <Word>SELECT</Word><Word>FROM</Word><Word>WHERE</Word><Word>JOIN</Word><Word>INNER</Word><Word>LEFT</Word>
              <Word>INSERT</Word><Word>INTO</Word><Word>VALUES</Word><Word>UPDATE</Word><Word>SET</Word><Word>DELETE</Word>
              <Word>CREATE</Word><Word>TABLE</Word><Word>ORDER</Word><Word>BY</Word><Word>GROUP</Word><Word>HAVING</Word>
              <Word>AND</Word><Word>OR</Word><Word>NOT</Word><Word>NULL</Word><Word>AS</Word><Word>ON</Word>
            </Keywords>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string TsXshd = """
        <SyntaxDefinition name="TypeScript" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#008000" />
          <Color name="Keyword" foreground="#0000FF" fontWeight="bold" />
          <Color name="String" foreground="#A31515" />
          <RuleSet>
            <Span color="Comment" begin="//" />
            <Span color="Comment" multiline="true" begin="/\*" end="\*/" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Keywords color="Keyword">
              <Word>const</Word><Word>let</Word><Word>var</Word><Word>function</Word><Word>return</Word><Word>if</Word>
              <Word>else</Word><Word>for</Word><Word>while</Word><Word>class</Word><Word>interface</Word><Word>type</Word>
              <Word>export</Word><Word>import</Word><Word>async</Word><Word>await</Word><Word>true</Word><Word>false</Word>
            </Keywords>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string TsDarkXshd = """
        <SyntaxDefinition name="TypeScript_Dark" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#7EC699" />
          <Color name="Keyword" foreground="#96B8FF" fontWeight="bold" />
          <Color name="String" foreground="#F2B495" />
          <RuleSet>
            <Span color="Comment" begin="//" />
            <Span color="Comment" multiline="true" begin="/\*" end="\*/" />
            <Span color="String"><Begin>"</Begin><End>"</End></Span>
            <Span color="String"><Begin>'</Begin><End>'</End></Span>
            <Keywords color="Keyword">
              <Word>const</Word><Word>let</Word><Word>var</Word><Word>function</Word><Word>return</Word><Word>if</Word>
              <Word>else</Word><Word>for</Word><Word>while</Word><Word>class</Word><Word>interface</Word><Word>type</Word>
              <Word>export</Word><Word>import</Word><Word>async</Word><Word>await</Word><Word>true</Word><Word>false</Word>
            </Keywords>
          </RuleSet>
        </SyntaxDefinition>
        """;
}
