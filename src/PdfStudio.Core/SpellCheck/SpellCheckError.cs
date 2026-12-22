namespace PdfStudio.Core.SpellCheck;

/// <summary>
/// Represents a single misspelled token inside a <see cref="Documents.Flow.FlowDocument"/>.
/// </summary>
public readonly record struct SpellCheckError(
    int BlockIndex,
    int StartOffset,
    int Length,
    string Word,
    int TableRow = -1,
    int TableCol = -1)
{
    public bool IsInTable => TableRow >= 0 && TableCol >= 0;
}
