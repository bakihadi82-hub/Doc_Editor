using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;

namespace PdfStudio.App.Views.Editors;

/// <summary>
/// Resolves AvaloniaEdit syntax highlighting definitions for built-in languages plus embedded
/// lightweight XSHD grammars for JSON, YAML, TOML, INI, TypeScript, Python, and SQL.
/// </summary>
internal static class CodeSyntaxHighlighter
{
    private static readonly Dictionary<string, IHighlightingDefinition?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IHighlightingDefinition? Resolve(string extension)
    {
        string ext = (extension ?? string.Empty).Trim().ToLowerInvariant();
        if (Cache.TryGetValue(ext, out var cached)) return cached;

        var def = HighlightingManager.Instance.GetDefinitionByExtension(ext);
        if (def is null && ext == ".md")
            def = HighlightingManager.Instance.GetDefinition("MarkDown");
        if (def is null && ext is ".htm")
            def = HighlightingManager.Instance.GetDefinitionByExtension(".html") ?? HighlightingManager.Instance.GetDefinition("HTML");
        if (def is null)
        {
            string? xshd = ext switch
            {
                ".json" => JsonXshd,
                ".yaml" or ".yml" => YamlXshd,
                ".toml" or ".ini" => IniTomlXshd,
                ".py" => PythonXshd,
                ".sql" => SqlXshd,
                ".ts" => HighlightingManager.Instance.GetDefinitionByExtension(".js") is { } jsDef ? null : TsXshd,
                _ => null
            };
            if (ext == ".ts" && xshd is null)
                def = HighlightingManager.Instance.GetDefinitionByExtension(".js");
            else if (xshd is not null)
                def = LoadXshd(xshd);
        }

        Cache[ext] = def;
        return def;
    }

    private static IHighlightingDefinition? LoadXshd(string xml)
    {
        using var sr = new StringReader(xml);
        using var xr = XmlReader.Create(sr);
        return HighlightingLoader.Load(xr, HighlightingManager.Instance);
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
}
