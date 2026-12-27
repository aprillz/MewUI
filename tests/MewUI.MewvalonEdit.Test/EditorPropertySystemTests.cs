using Aprillz.MewUI;
using Aprillz.MewUI.MewvalonEdit;
using Aprillz.MewUI.MewvalonEdit.Document;
using Aprillz.MewUI.MewvalonEdit.Editing;

namespace MewUI.MewvalonEdit.Test;

/// <summary>
/// The editor's properties are MewProperties wherever AvalonEdit declares a DependencyProperty, so
/// they can be bound and styled instead of only assigned. Compiling proves nothing about that.
/// </summary>
[TestClass]
public sealed class EditorPropertySystemTests
{
    [TestMethod]
    public void BindingDrivesThePropertyAndTheChangeReachesTheSurface()
    {
        var editor = new TextEditor { Text = "bind me" };
        var wrap = new ObservableValue<bool>(false);

        editor.SetBinding(TextEditor.WordWrapProperty, wrap);
        wrap.Value = true;

        // The binding has to land on the surface, not just in the property store, or wrapping
        // would be a value nobody reads.
        Assert.IsTrue(editor.WordWrap);
        Assert.IsTrue(editor.Surface.Wrap);
    }

    [TestMethod]
    public void AssigningThroughTheDescriptorTakesTheSamePath()
    {
        var editor = new TextEditor { Text = "one\ntwo" };

        editor.SetCurrentValue(TextEditor.ShowLineNumbersProperty, true);

        Assert.IsTrue(editor.ShowLineNumbers);
        Assert.IsTrue(editor.TextArea.LeftMargins[0].IsVisible);
    }

    [TestMethod]
    public void TheDocumentPropertyStillRejectsNull()
    {
        var editor = new TextEditor();

        // The CLR setter is no longer where the null check lives, so the descriptor path has to
        // carry it: SetValue must not be a way around the contract.
        Assert.ThrowsExactly<ArgumentNullException>(() => editor.Document = null!);
        Assert.ThrowsExactly<ArgumentNullException>(
            () => editor.SetCurrentValue(TextEditor.DocumentProperty, null));
        Assert.IsNotNull(editor.Document);
    }

    [TestMethod]
    public void ReplacingTheDocumentMovesTheChangeSubscription()
    {
        var editor = new TextEditor { Text = "first" };
        var replaced = new TextDocument { Text = "second" };
        var first = editor.Document;

        editor.Document = replaced;
        int changes = 0;
        editor.TextChanged += (_, _) => changes++;

        // The old document must be let go, or edits to a detached document would still raise the
        // editor's events.
        first.Text = "edited away";
        Assert.AreEqual(0, changes);

        replaced.Text = "edited here";
        Assert.IsGreaterThan(0, changes);
    }

    [TestMethod]
    public void TheCaretOffset_FollowsItsSource_AndEditingReachesTheSource()
    {
        var offset = new ObservableValue<int>(3);
        var editor = new TextEditor();
        editor.SetBinding(TextEditor.CaretOffsetProperty, offset, BindingMode.TwoWay);
        Assert.AreEqual(0, editor.CaretOffset);

        editor.Document = new TextDocument("abcdef");
        Assert.AreEqual((3, 3), (editor.CaretOffset, offset.Value), "the offset waits for its document");

        editor.Surface.ReplaceSelection("XY");
        Assert.AreEqual((5, 5), (editor.CaretOffset, offset.Value));

        editor.Select(1, 2);
        editor.CaretOffset = editor.CaretOffset;
        Assert.AreEqual((3, 0, 3), (editor.CaretOffset, editor.SelectionLength, offset.Value));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnExceptionOfACaretHandler_ReachesWhoeverMovedTheCaret(bool isBound)
    {
        var offset = new ObservableValue<int>(0);
        var editor = new TextEditor { Text = "abcdef" };
        if (isBound)
        {
            editor.SetBinding(TextEditor.CaretOffsetProperty, offset, BindingMode.TwoWay);
        }

        editor.TextArea.Caret.PositionChanged += (_, _) => throw new InvalidOperationException();

        Assert.ThrowsExactly<InvalidOperationException>(() => editor.CaretOffset = 2);
        Assert.ThrowsExactly<InvalidOperationException>(() => editor.TextArea.Caret.Offset = 3);
        Assert.ThrowsExactly<InvalidOperationException>(() => editor.Surface.MoveCaret(4, extendSelection: false));

        Assert.AreEqual((4, 4, isBound ? 4 : 0), (editor.CaretOffset, editor.GetValue(TextEditor.CaretOffsetProperty), offset.Value));
    }

    [TestMethod]
    public void TheModifiedState_FollowsTheDocument_AndItsSourceMarksIt()
    {
        var modified = new ObservableValue<bool>(false);
        var editor = new TextEditor { Text = "abcdef" };
        editor.SetBinding(TextEditor.IsModifiedProperty, modified, BindingMode.TwoWay);

        editor.Document.Replace(0, 1, "X");
        Assert.IsTrue(modified.Value);
        editor.Undo();
        Assert.IsFalse(modified.Value);

        editor.Document.Replace(0, 1, "X");
        modified.Value = false;
        Assert.IsFalse(editor.IsModified, "saving through the source left the document modified");
        Assert.IsTrue(editor.Document.UndoStack.IsOriginalFile);

        var other = new TextDocument("other");
        other.Replace(0, 1, "X");
        editor.Document = other;
        Assert.IsTrue(modified.Value, "the state of the new document was not reported");

        editor.IsModified = true;
        other.UndoStack.Undo();
        Assert.IsTrue(editor.IsModified, "assigning true did not drop the marker");
    }

    [TestMethod]
    public void TheUndoState_AndTheSelectionForeground_GoThroughTheSurface()
    {
        var editor = new TextEditor { Text = "abcdef" };
        var undo = new List<bool>();
        editor.ObserveProperty(TextEditor.CanUndoProperty, undo.Add);

        editor.Document.Replace(0, 1, "X");
        editor.Undo();
        CollectionAssert.AreEqual(new[] { true, false }, undo);
        Assert.IsTrue(editor.GetValue(TextEditor.CanRedoProperty));

        var foreground = new ObservableValue<Color?>(Color.FromRgb(4, 5, 6));
        editor.TextArea.SetBinding(TextArea.SelectionForegroundProperty, foreground);
        Assert.AreEqual(foreground.Value, editor.Surface.SelectionForeground);
    }
}
