using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

public sealed partial class RichDocumentCanvasControl
{
    private static readonly DataFormat<string> HtmlClipboardFormat =
        DataFormat.CreateStringPlatformFormat("HTML Format");

    private static readonly DataFormat<string> RtfClipboardFormat =
        DataFormat.CreateStringPlatformFormat("Rich Text Format");

    public async Task CopyToClipboardAsync()
    {
        try
        {
            var vm = Workspace;
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (vm is null || clipboard is null || vm.Selection.IsEmpty) return;

            var selectedBlocks = vm.ExtractSelectedBlocks();
            if (selectedBlocks.Count == 0) return;

            string plain = FlowClipboardCodec.SerializePlainText(selectedBlocks);
            string html = FlowClipboardCodec.SerializeHtmlFragment(selectedBlocks, vm.Document.StyleSheet);
            string rtf = FlowClipboardCodec.SerializeRtf(selectedBlocks, vm.Document.StyleSheet);

            var transfer = new DataTransfer();
            var item = new DataTransferItem();
            item.SetText(plain);
            item.Set(HtmlClipboardFormat, html);
            item.Set(RtfClipboardFormat, rtf);
            transfer.Add(item);
            await clipboard.SetDataAsync(transfer);
        }
        catch (Exception)
        {
            // Ignore transient OS clipboard lock contention.
        }
    }

    public async Task CutToClipboardAsync()
    {
        try
        {
            await CopyToClipboardAsync();
            Workspace?.DeleteSelection();
            ResetCaretBlink();
        }
        catch (Exception)
        {
            // Ignore transient OS clipboard lock contention.
        }
    }

    public async Task PasteFromClipboardAsync()
    {
        try
        {
            var vm = Workspace;
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (vm is null || clipboard is null) return;

            string? html = await clipboard.TryGetValueAsync(HtmlClipboardFormat);
            if (!string.IsNullOrWhiteSpace(html) && FlowClipboardCodec.TryParseHtml(html, out var htmlBlocks))
            {
                vm.PasteBlocks(htmlBlocks);
                ResetCaretBlink();
                return;
            }

            string? rtf = await clipboard.TryGetValueAsync(RtfClipboardFormat);
            if (!string.IsNullOrWhiteSpace(rtf) && FlowClipboardCodec.TryParseRtf(rtf, out var rtfBlocks))
            {
                vm.PasteBlocks(rtfBlocks);
                ResetCaretBlink();
                return;
            }

            string? text = await clipboard.TryGetTextAsync();
            if (!string.IsNullOrEmpty(text))
            {
                vm.InsertTextAtCaret(text, isTyping: false);
                ResetCaretBlink();
            }
        }
        catch (Exception)
        {
            // Ignore transient OS clipboard lock contention.
        }
    }
}
