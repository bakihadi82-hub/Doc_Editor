using CommunityToolkit.Mvvm.Input;
using PdfStudio.App.Services;
using PdfStudio.Core.Formats;
using SkiaSharp;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    public event Func<Task<(byte[] Bytes, string MimeType, string FileName)?>>? RequestInsertImageFile;

    public bool IsRichDocSpellingDialogOpen => ActiveRichDocTab?.IsSpellingDialogOpen == true;
    public bool IsRichDocWordCountDialogOpen => ActiveRichDocTab?.IsWordCountDialogOpen == true;

    public bool ShowStatusRichDocSpelling => HasOpenDocument && IsRichDocWorkspaceActive;
    public string StatusRichDocSpellingText => ActiveRichDocTab?.SpellCheckStatusText ?? string.Empty;
    public bool StatusRichDocHasSpellingErrors => ActiveRichDocTab?.HasSpellingErrors == true;

    private RichDocWorkspaceViewModel? _subscribedRichDoc;

    private void SyncRichDocSubscriptions(DocumentTabViewModel? next)
    {
        if (_subscribedRichDoc is not null)
        {
            _subscribedRichDoc.PropertyChanged -= OnActiveRichDocPropertyChanged;
            _subscribedRichDoc = null;
        }
        if (next is RichDocWorkspaceViewModel rich)
        {
            _subscribedRichDoc = rich;
            rich.MeasurementUnits = MeasurementUnits;
            rich.SpellCheckLanguage = SpellCheckLanguage;
            SetZoomPercentFromViewport(rich.ZoomPercent);
            rich.PropertyChanged += OnActiveRichDocPropertyChanged;
        }
        NotifyRichDocShellBindings();
    }

    private void OnActiveRichDocPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(RichDocWorkspaceViewModel.IsSpellingDialogOpen):
                OnPropertyChanged(nameof(IsRichDocSpellingDialogOpen));
                break;
            case nameof(RichDocWorkspaceViewModel.IsWordCountDialogOpen):
                OnPropertyChanged(nameof(IsRichDocWordCountDialogOpen));
                break;
            case nameof(RichDocWorkspaceViewModel.SpellCheckStatusText):
            case nameof(RichDocWorkspaceViewModel.HasSpellingErrors):
                OnPropertyChanged(nameof(StatusRichDocSpellingText));
                OnPropertyChanged(nameof(StatusRichDocHasSpellingErrors));
                break;
            case nameof(RichDocWorkspaceViewModel.CurrentPage):
            case nameof(RichDocWorkspaceViewModel.TotalPages):
            case nameof(RichDocWorkspaceViewModel.StatusSnapshot):
                OnPropertyChanged(nameof(StatusPageOrPositionText));
                OnPropertyChanged(nameof(StatusStatsText));
                break;
            case nameof(RichDocWorkspaceViewModel.IsTableSelected):
                OnPropertyChanged(nameof(ShowTableDesignTab));
                SyncContextualRibbonTab();
                break;
            case nameof(RichDocWorkspaceViewModel.IsDirty):
                HasUnsavedChanges = ActiveTab?.IsDirty == true;
                break;
        }
    }

    private void NotifyRichDocShellBindings()
    {
        OnPropertyChanged(nameof(IsRichDocSpellingDialogOpen));
        OnPropertyChanged(nameof(IsRichDocWordCountDialogOpen));
        OnPropertyChanged(nameof(ShowStatusRichDocSpelling));
        OnPropertyChanged(nameof(StatusRichDocSpellingText));
        OnPropertyChanged(nameof(StatusRichDocHasSpellingErrors));
    }

    [RelayCommand]
    private async Task InsertRichDocImageAsync()
    {
        var rich = ActiveRichDocTab;
        if (rich is null || RequestInsertImageFile is null) return;
        var picked = await RequestInsertImageFile.Invoke();
        if (picked is not { } file || file.Bytes.Length == 0) return;

        try
        {
            using var bmp = SKBitmap.Decode(file.Bytes);
            double wPt = bmp is not null ? bmp.Width * 72.0 / 96.0 : 240.0;
            double hPt = bmp is not null ? bmp.Height * 72.0 / 96.0 : 160.0;
            rich.InsertInlineImage(file.Bytes, file.MimeType, wPt, hPt, file.FileName);
            ShowToast($"Inserted {file.FileName}");
        }
        catch (Exception ex)
        {
            ShowExceptionDialog(ex, "MainWindowViewModel.InsertRichDocImageAsync", file.FileName);
        }
    }
}
