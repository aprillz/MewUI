using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The paste command reads the clipboard without blocking, so the control can change before the text arrives.
/// </summary>
[TestClass]
public sealed class TextPasteAsyncTests
{
    [TestMethod]
    public void PasteCommand_InsertsWhenTheTextArrives()
    {
        var clipboard = new DeferredClipboard();
        var (window, textBox) = CreateHost(clipboard, "ab");
        textBox.Select(1, 0);

        var pending = window.CommandRouter.ExecuteAsync(StandardCommands.Paste, window.CommandRouter.CaptureTarget(textBox));
        Assert.AreEqual("ab", textBox.Text);

        clipboard.Complete("X\nY");

        Assert.IsTrue(pending.IsCompletedSuccessfully);
        Assert.AreEqual("aX Yb", textBox.Text);
    }

    [TestMethod]
    public void TextTypedWhileReading_DropsThePaste()
    {
        var clipboard = new DeferredClipboard();
        var (_, textBox) = CreateHost(clipboard, "ab");

        var pending = textBox.PasteAsync();
        textBox.AppendText("c");
        clipboard.Complete("X");

        Assert.IsTrue(pending.IsCompletedSuccessfully);
        Assert.AreEqual("abc", textBox.Text);
    }

    [TestMethod]
    public void SelectionMovedWhileReading_DropsThePaste()
    {
        var clipboard = new DeferredClipboard();
        var (_, textBox) = CreateHost(clipboard, "ab");
        textBox.Select(0, 0);

        _ = textBox.PasteAsync();
        textBox.Select(0, 2);
        clipboard.Complete("X");

        Assert.AreEqual("ab", textBox.Text);
    }

    [TestMethod]
    public void DisabledWhileReading_DropsThePaste()
    {
        var clipboard = new DeferredClipboard();
        var (_, textBox) = CreateHost(clipboard, "ab");

        _ = textBox.PasteAsync();
        textBox.IsEnabled = false;
        clipboard.Complete("X");

        Assert.AreEqual("ab", textBox.Text);
    }

    [TestMethod]
    public void ReadOnlyOrDetachedWhileReading_DropsThePaste()
    {
        var clipboard = new DeferredClipboard();
        var (_, textBox) = CreateHost(clipboard, "ab");
        _ = textBox.PasteAsync();
        textBox.IsReadOnly = true;
        clipboard.Complete("X");
        Assert.AreEqual("ab", textBox.Text);

        clipboard = new DeferredClipboard();
        (var window, textBox) = CreateHost(clipboard, "ab");
        _ = textBox.PasteAsync();
        window.Content = null;
        clipboard.Complete("X");
        Assert.AreEqual("ab", textBox.Text);
    }

    [TestMethod]
    public void SynchronousClipboard_PastesBeforePasteAsyncReturns()
    {
        var (_, textBox) = CreateHost(new SynchronousClipboard(), "ab");
        textBox.Select(0, 2);

        var pending = textBox.PasteAsync();

        Assert.IsTrue(pending.IsCompletedSuccessfully);
        Assert.AreEqual("payload", textBox.Text);
    }

    [TestMethod]
    public void Paste_StaysSynchronous()
    {
        var (_, textBox) = CreateHost(new DeferredClipboard { Text = "now" }, string.Empty);

        textBox.Paste();

        Assert.AreEqual("now", textBox.Text);
    }

    private static (Window Window, TextBox TextBox) CreateHost(IClipboardService clipboard, string text)
    {
        var textBox = new TextBox { ClipboardService = clipboard, Text = text };
        var window = new Window();
        window.AttachBackend(new HeadlessWindowBackend());
        window.Content = textBox;
        return (window, textBox);
    }

    private sealed class DeferredClipboard : IClipboardService
    {
        private readonly TaskCompletionSource<string?> _read = new();

        public string Text { get; set; } = string.Empty;

        public void Complete(string? text) => _read.SetResult(text);

        public bool TrySetText(string text) => false;

        public bool TryGetText(out string text)
        {
            text = Text;
            return true;
        }

        public ValueTask<string?> GetTextAsync(CancellationToken cancellationToken = default) => new(_read.Task);
    }

    private sealed class SynchronousClipboard : IClipboardService
    {
        public bool TrySetText(string text) => true;

        public bool TryGetText(out string text)
        {
            text = "payload";
            return true;
        }
    }
}
