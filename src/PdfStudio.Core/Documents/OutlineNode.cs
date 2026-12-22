namespace PdfStudio.Core.Documents;

/// <summary>
/// Format-agnostic navigation outline node used by the shell navigation pane.
/// </summary>
public sealed record OutlineNode(
    string Title,
    int? TargetPageIndex = null,
    string? TargetAnchor = null,
    int Level = 0,
    IReadOnlyList<OutlineNode>? Children = null)
{
    public IReadOnlyList<OutlineNode> ChildNodes => Children ?? [];

    public static OutlineNode FromPdfOutline(PdfOutlineNode node, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(node);
        IReadOnlyList<OutlineNode>? children = node.Children.Count > 0
            ? node.Children.Select(c => FromPdfOutline(c, level + 1)).ToList()
            : null;
        return new OutlineNode(node.Title, node.TargetPageIndex, TargetAnchor: null, Level: level, Children: children);
    }
}
