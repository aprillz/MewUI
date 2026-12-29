using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Platform.Win32;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Core;

[TestClass]
public sealed class DialogPolicyTests
{
    [TestMethod]
    public void FileDialogOptions_PreferNativeByDefault()
    {
        Assert.IsTrue(new OpenFileDialogOptions().PreferNative);
        Assert.IsTrue(new SaveFileDialogOptions().PreferNative);
        Assert.IsTrue(new FolderDialogOptions().PreferNative);
    }

    [TestMethod]
    public void FileDialog_ManagedSelectionTreatsNativeAsPreference()
    {
        Assert.IsTrue(FileDialog.ShouldUseManaged(preferNative: false, nativeAvailable: false, managedSupported: true));
        Assert.IsTrue(FileDialog.ShouldUseManaged(preferNative: false, nativeAvailable: true, managedSupported: true));
        Assert.IsTrue(FileDialog.ShouldUseManaged(preferNative: true, nativeAvailable: false, managedSupported: true));
        Assert.IsFalse(FileDialog.ShouldUseManaged(preferNative: true, nativeAvailable: true, managedSupported: true));
    }

    [TestMethod]
    public void FileDialog_DisabledManagedSupportNeverProvidesNativeFallback()
    {
        Assert.IsTrue(FileDialog.ShouldUseManaged(preferNative: false, nativeAvailable: false, managedSupported: false));
        Assert.IsTrue(FileDialog.ShouldUseManaged(preferNative: false, nativeAvailable: true, managedSupported: false));
        Assert.IsFalse(FileDialog.ShouldUseManaged(preferNative: true, nativeAvailable: false, managedSupported: false));
        Assert.IsFalse(FileDialog.ShouldUseManaged(preferNative: true, nativeAvailable: true, managedSupported: false));
    }

    [TestMethod]
    public void NativeMessageBox_MapsEveryIconToManagedPrompt()
    {
        Assert.AreEqual(PromptIconKind.None, NativeMessageBox.ToManagedIcon(NativeMessageBoxIcon.None));
        Assert.AreEqual(PromptIconKind.Info, NativeMessageBox.ToManagedIcon(NativeMessageBoxIcon.Information));
        Assert.AreEqual(PromptIconKind.Warning, NativeMessageBox.ToManagedIcon(NativeMessageBoxIcon.Warning));
        Assert.AreEqual(PromptIconKind.Error, NativeMessageBox.ToManagedIcon(NativeMessageBoxIcon.Error));
        Assert.AreEqual(PromptIconKind.Question, NativeMessageBox.ToManagedIcon(NativeMessageBoxIcon.Question));
    }

    [TestMethod]
    public void NativeMessageBox_MapsEveryButtonSetToManagedPrompt()
    {
        CollectionAssert.AreEqual(
            new[] { MessageButtonRole.Accept },
            NativeMessageBox.ToManagedButtons(NativeMessageBoxButtons.Ok).Select(static x => x.Role).ToArray());
        CollectionAssert.AreEqual(
            new[] { MessageButtonRole.Accept, MessageButtonRole.Reject },
            NativeMessageBox.ToManagedButtons(NativeMessageBoxButtons.OkCancel).Select(static x => x.Role).ToArray());
        CollectionAssert.AreEqual(
            new[] { MessageButtonRole.Accept, MessageButtonRole.Destructive },
            NativeMessageBox.ToManagedButtons(NativeMessageBoxButtons.YesNo).Select(static x => x.Role).ToArray());
        CollectionAssert.AreEqual(
            new[] { MessageButtonRole.Accept, MessageButtonRole.Destructive, MessageButtonRole.Reject },
            NativeMessageBox.ToManagedButtons(NativeMessageBoxButtons.YesNoCancel).Select(static x => x.Role).ToArray());
    }

    /// <summary>The result of pressing each button in order, then of closing without one.</summary>
    [TestMethod]
    [DataRow(NativeMessageBoxButtons.Ok, new object?[] { true, true })]
    [DataRow(NativeMessageBoxButtons.OkCancel, new object?[] { true, false, false })]
    [DataRow(NativeMessageBoxButtons.YesNo, new object?[] { true, false, null })]
    [DataRow(NativeMessageBoxButtons.YesNoCancel, new object?[] { true, false, null, null })]
    public void ManagedMessageBox_TellsNoFromCancel(NativeMessageBoxButtons buttons, object?[] expected)
    {
        if (!OperatingSystem.IsWindows()) { Assert.Inconclusive("GDI backend is Windows-only."); return; }

        var actual = new List<object?>();
        for (int index = 0; index < expected.Length; index++)
        {
            var roles = NativeMessageBox.ToManagedButtons(buttons);
            var box = new MessageBoxWindow("message", buttons: roles);
            box.AttachBackend(new HeadlessWindowBackend());
            if (index < roles.Count)
            {
                FindButton((Element)box.Content!, roles[index].Text)!.RaiseClick();
            }

            box.RaiseClosed();
            actual.Add(box.DialogResult);
        }

        CollectionAssert.AreEqual(expected, actual);
    }

    [TestMethod]
    public void Win32MessageBox_ReturnsTheSameResultsAsTheManagedOne()
    {
        const int ID_OK = 1;
        const int ID_CANCEL = 2;
        const int ID_YES = 6;
        const int ID_NO = 7;

        Assert.IsTrue(Win32MessageBoxService.ToResult(ID_OK, NativeMessageBoxButtons.OkCancel));
        Assert.IsFalse(Win32MessageBoxService.ToResult(ID_CANCEL, NativeMessageBoxButtons.OkCancel));
        Assert.IsTrue(Win32MessageBoxService.ToResult(ID_YES, NativeMessageBoxButtons.YesNo));
        Assert.IsFalse(Win32MessageBoxService.ToResult(ID_NO, NativeMessageBoxButtons.YesNo));
        Assert.IsTrue(Win32MessageBoxService.ToResult(ID_YES, NativeMessageBoxButtons.YesNoCancel));
        Assert.IsFalse(Win32MessageBoxService.ToResult(ID_NO, NativeMessageBoxButtons.YesNoCancel));
        Assert.IsNull(Win32MessageBoxService.ToResult(ID_CANCEL, NativeMessageBoxButtons.YesNoCancel));
    }

    private static Button? FindButton(Element element, string text)
    {
        if (element is Button { Content: Label label } button && label.Text == text)
        {
            return button;
        }

        return element is Panel panel
            ? panel.Children.Select(child => FindButton(child, text)).FirstOrDefault(static found => found is not null)
            : null;
    }
}
