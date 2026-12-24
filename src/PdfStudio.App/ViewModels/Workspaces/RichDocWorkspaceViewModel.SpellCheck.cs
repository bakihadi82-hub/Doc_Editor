using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.SpellCheck;

namespace PdfStudio.App.ViewModels;

public sealed partial class RichDocWorkspaceViewModel
{
    [ObservableProperty] private string _spellCheckLanguage = "en-US";
    [ObservableProperty] private IReadOnlyList<SpellCheckError> _spellingErrors = [];
    [ObservableProperty] private bool _isSpellingDialogOpen;
    [ObservableProperty] private string _currentMisspelledWord = string.Empty;
    [ObservableProperty] private string _spellingReplacementText = string.Empty;
    [ObservableProperty] private bool _isWordCountDialogOpen;

    private SpellCheckError? _currentSpellingError;
    private readonly List<string> _ignoredInSession = [];

    public ObservableCollection<string> CurrentSpellingSuggestions { get; } = [];

    public int MisspelledCount => SpellingErrors.Count;
    public bool HasSpellingErrors => SpellingErrors.Count > 0;
    public string SpellCheckStatusText => SpellingErrors.Count == 0
        ? $"{SpellCheckLanguage} · OK"
        : $"{SpellCheckLanguage} · {SpellingErrors.Count} issue{(SpellingErrors.Count == 1 ? "" : "s")}";

    public int StatPages => TotalPages;
    public int StatWords => Document.WordCount;
    public int StatCharacters => Document.CharacterCount;
    public int StatCharactersNoSpaces => Document.CharacterCountNoSpaces;
    public int StatParagraphs => Document.ParagraphCount;

    partial void OnSpellCheckLanguageChanged(string value)
    {
        _spellCheck.Language = value;
        OnPropertyChanged(nameof(SpellCheckStatusText));
        ScheduleSpellCheck(immediate: true);
    }

    partial void OnSpellingErrorsChanged(IReadOnlyList<SpellCheckError> value)
    {
        OnPropertyChanged(nameof(MisspelledCount));
        OnPropertyChanged(nameof(HasSpellingErrors));
        OnPropertyChanged(nameof(SpellCheckStatusText));
        RequestInvalidateCanvas?.Invoke();
    }

    public void ScheduleSpellCheck(bool immediate = false)
    {
        _spellCheckCts?.Cancel();
        _spellCheckCts?.Dispose();
        var cts = new CancellationTokenSource();
        _spellCheckCts = cts;
        var ct = cts.Token;

        IReadOnlyList<SpellCheckBlockInput>? eagerSnapshot = immediate && Avalonia.Threading.Dispatcher.UIThread.CheckAccess()
            ? CaptureSpellCheckSnapshot()
            : null;

        _ = Task.Run(async () =>
        {
            try
            {
                if (!immediate) await Task.Delay(260, ct);
                ct.ThrowIfCancellationRequested();

                IReadOnlyList<SpellCheckBlockInput> snapshot;
                if (eagerSnapshot is not null)
                {
                    snapshot = eagerSnapshot;
                }
                else if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                {
                    snapshot = CaptureSpellCheckSnapshot();
                }
                else
                {
                    snapshot = await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(CaptureSpellCheckSnapshot);
                }

                ct.ThrowIfCancellationRequested();
                var results = await _spellCheck.CheckSnapshotAsync(snapshot, ct);
                if (!ct.IsCancellationRequested)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (!ct.IsCancellationRequested) SpellingErrors = results;
                    });
                }
            }
            catch (OperationCanceledException) { }
            catch (InvalidOperationException) { }
        }, ct);
    }

    private List<SpellCheckBlockInput> CaptureSpellCheckSnapshot()
    {
        var blocks = Document.Blocks;
        var snapshot = new List<SpellCheckBlockInput>(blocks.Count);
        for (int bIdx = 0; bIdx < blocks.Count; bIdx++)
        {
            switch (blocks[bIdx])
            {
                case FlowParagraphBlock para:
                    if (!string.IsNullOrWhiteSpace(para.PlainText))
                        snapshot.Add(new SpellCheckBlockInput(bIdx, para.PlainText));
                    break;
                case FlowTableBlock table:
                    for (int r = 0; r < table.Rows.Count; r++)
                    {
                        var row = table.Rows[r];
                        for (int c = 0; c < row.Cells.Count; c++)
                        {
                            string cellText = row.Cells[c].Text;
                            if (!string.IsNullOrWhiteSpace(cellText))
                                snapshot.Add(new SpellCheckBlockInput(bIdx, cellText, r, c));
                        }
                    }
                    break;
            }
        }
        return snapshot;
    }

    public IReadOnlyList<string> GetSuggestionsForError(SpellCheckError error) =>
        _spellCheck.Suggest(error.Word, maxSuggestions: 5);

    public void ReplaceSpellingError(SpellCheckError error, string replacement)
    {
        if (error.BlockIndex < 0 || error.BlockIndex >= Document.Blocks.Count) return;
        RecordUndo(FlowTransactionKind.BulkReplace, Selection.Active, true);
        if (error.IsInTable && Document.Blocks[error.BlockIndex] is FlowTableBlock tbl)
        {
            var cell = tbl.GetCell(error.TableRow, error.TableCol);
            if (cell is not null && error.StartOffset >= 0 && error.StartOffset + error.Length <= cell.Text.Length)
            {
                cell.Text = cell.Text.Remove(error.StartOffset, error.Length).Insert(error.StartOffset, replacement);
                tbl.BumpRevision();
                SyncSingleBlockAdapter(error.BlockIndex);
                CommitMutation();
            }
        }
        else if (Document.Blocks[error.BlockIndex] is FlowParagraphBlock p &&
                 error.StartOffset >= 0 && error.StartOffset + error.Length <= p.PlainText.Length)
        {
            var template = p.GetRunAtOffset(error.StartOffset).CloneWithText(string.Empty);
            p.DeleteRange(error.StartOffset, error.Length);
            p.InsertText(error.StartOffset, replacement, template);
            SyncSingleBlockAdapter(error.BlockIndex);
            CommitMutation();
        }
    }

    public void AddWordToDictionary(string word)
    {
        _spellCheck.AddToDictionary(word);
        ScheduleSpellCheck(immediate: true);
    }

    public void IgnoreAllWord(string word)
    {
        _spellCheck.IgnoreAll(word);
        _ignoredInSession.Add(word);
        ScheduleSpellCheck(immediate: true);
    }

    [RelayCommand]
    private void OpenSpellingDialog()
    {
        IsSpellingDialogOpen = true;
        AdvanceToNextSpellingError();
    }

    [RelayCommand] private void CloseSpellingDialog() => IsSpellingDialogOpen = false;

    [RelayCommand]
    private void ChangeSpelling(string? suggestion)
    {
        if (_currentSpellingError is not { } err) return;
        string repl = string.IsNullOrWhiteSpace(suggestion) ? SpellingReplacementText : suggestion;
        if (string.IsNullOrWhiteSpace(repl)) return;
        ReplaceSpellingError(err, repl);
        // Optimistically remove replaced item so the dialog advances cleanly.
        var remaining = SpellingErrors.Where(e => e != err).ToList();
        SpellingErrors = remaining;
        AdvanceToNextSpellingError();
    }

    [RelayCommand]
    private void IgnoreOnceSpelling()
    {
        if (_currentSpellingError is not { } err) return;
        SpellingErrors = SpellingErrors.Where(e => e != err).ToList();
        AdvanceToNextSpellingError();
    }

    [RelayCommand]
    private void IgnoreAllSpelling()
    {
        if (_currentSpellingError is not { } err) return;
        IgnoreAllWord(err.Word);
        SpellingErrors = SpellingErrors.Where(e => !string.Equals(e.Word, err.Word, StringComparison.OrdinalIgnoreCase)).ToList();
        AdvanceToNextSpellingError();
    }

    [RelayCommand]
    private void AddCurrentWordToDictionary()
    {
        if (_currentSpellingError is not { } err) return;
        AddWordToDictionary(err.Word);
        SpellingErrors = SpellingErrors.Where(e => !string.Equals(e.Word, err.Word, StringComparison.OrdinalIgnoreCase)).ToList();
        AdvanceToNextSpellingError();
    }

    private void AdvanceToNextSpellingError()
    {
        CurrentSpellingSuggestions.Clear();
        if (SpellingErrors.Count == 0)
        {
            _currentSpellingError = null;
            CurrentMisspelledWord = string.Empty;
            SpellingReplacementText = string.Empty;
            return;
        }
        var err = SpellingErrors[0];
        _currentSpellingError = err;
        CurrentMisspelledWord = err.Word;
        var suggestions = _spellCheck.Suggest(err.Word, 5);
        foreach (string s in suggestions) CurrentSpellingSuggestions.Add(s);
        SpellingReplacementText = suggestions.FirstOrDefault() ?? err.Word;
        FocusMatch(new FlowSearchMatch(err.BlockIndex, err.StartOffset, err.Length, err.TableRow, err.TableCol));
    }

    [RelayCommand]
    private void OpenWordCountDialog()
    {
        OnPropertyChanged(nameof(StatPages));
        OnPropertyChanged(nameof(StatWords));
        OnPropertyChanged(nameof(StatCharacters));
        OnPropertyChanged(nameof(StatCharactersNoSpaces));
        OnPropertyChanged(nameof(StatParagraphs));
        IsWordCountDialogOpen = true;
    }

    [RelayCommand] private void CloseWordCountDialog() => IsWordCountDialogOpen = false;
}
