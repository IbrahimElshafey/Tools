using System.Runtime.InteropServices;
using System.Windows;

namespace AlRajhiParser.App.Services;

/// <summary>The clipboard, behind an interface so a view model can be tested without one.</summary>
public interface IClipboardService
{
    void SetText(string text);
}

/// <inheritdoc />
public sealed class ClipboardService : IClipboardService
{
    public void SetText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException)
        {
            // Another process owns the clipboard; losing a copy is not worth an error dialog.
        }
    }
}
