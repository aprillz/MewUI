using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Text.Editing;

namespace MewUI.Test.Controls;

/// <summary>The caret, the document and the undo state of a text control follow bindings and report to them.</summary>
[TestClass]
public sealed class TextCaretBindingTests
{
    [TestMethod]
    public void TheCaret_FollowsItsSource_AndMovingItReachesTheSource()
    {
        var caret = new ObservableValue<int>(2);
        var box = new TextBox { Text = "hello" };
        box.SetBinding(TextBase.CaretPositionProperty, caret, BindingMode.TwoWay);
        Assert.AreEqual(2, box.CaretPosition);

        box.MoveCaret(4, extendSelection: true);
        Assert.AreEqual((4, 2, 2), (caret.Value, box.SelectionStart, box.SelectionLength), "reporting the caret keeps the selection");

        caret.Value = 1;
        Assert.AreEqual((1, 0), (box.CaretPosition, box.SelectionLength));

        caret.Value = 99;
        Assert.AreEqual((5, 5), (box.CaretPosition, box.GetValue(TextBase.CaretPositionProperty)));
    }

    [TestMethod]
    public void AssigningThePositionTheCaretHas_ClearsTheSelection()
    {
        var box = new TextBox { Text = "hello" };
        box.Select(1, 3);

        box.CaretPosition = box.CaretPosition;

        Assert.AreEqual((4, 0), (box.CaretPosition, box.SelectionLength));
    }

    [TestMethod]
    public void APositionBoundBeforeTheText_IsReachedOnceTheTextIsThere()
    {
        var caret = new ObservableValue<int>(3);
        var single = new TextBox();
        single.SetBinding(TextBase.CaretPositionProperty, caret, BindingMode.TwoWay);
        var multi = new MultiLineTextBox();
        multi.SetBinding(TextBase.CaretPositionProperty, caret, BindingMode.TwoWay);

        single.Text = "hello";
        multi.Document = new EditableTextDocument("hello");

        Assert.AreEqual((3, 3, 3), (single.CaretPosition, multi.CaretPosition, caret.Value));
    }

    [TestMethod]
    public void AnObserverThatMovesTheCaret_HasTheLastWord()
    {
        var box = new TextBox { Text = "hello" };
        box.ObserveProperty(TextBase.CaretPositionProperty, position => box.CaretPosition = Math.Min(position, 2));

        box.MoveCaret(4, extendSelection: false);

        Assert.AreEqual((2, 2), (box.CaretPosition, box.GetValue(TextBase.CaretPositionProperty)));
    }

    [TestMethod]
    public void TheDocument_FollowsItsSource_AndNullIsRefused()
    {
        var first = new EditableTextDocument("first");
        var document = new ObservableValue<EditableTextDocument>(first);
        var box = new MultiLineTextBox();
        Assert.AreSame(box.Document, box.GetValue(MultiLineTextBox.DocumentProperty));

        box.SetBinding(MultiLineTextBox.DocumentProperty, document);
        Assert.AreEqual((first, "first"), (box.Document, box.Text));

        document.Value = new EditableTextDocument("second");
        Assert.AreEqual("second", box.Text);

        box.ClearBinding(MultiLineTextBox.DocumentProperty);
        Assert.AreSame(document.Value, box.Document);
        Assert.AreSame(document.Value, box.GetValue(MultiLineTextBox.DocumentProperty));
        Assert.ThrowsExactly<ArgumentNullException>(() => box.Document = null!);
    }

    [TestMethod]
    public void TheUndoState_IsReportedWhenItChanges()
    {
        var box = new MultiLineTextBox();
        var states = new List<(bool CanUndo, bool CanRedo)>();
        void Record() => states.Add((box.GetValue(TextBase.CanUndoProperty), box.GetValue(TextBase.CanRedoProperty)));
        box.ObserveProperty(TextBase.CanUndoProperty, _ => Record());
        box.ObserveProperty(TextBase.CanRedoProperty, _ => Record());

        box.ReplaceSelection("a");
        box.ReplaceSelection("b");
        Assert.AreEqual((true, false), states.Single());

        box.Undo();
        box.Undo();
        Assert.AreEqual((false, true), states[^1]);

        box.Document.ClearUndoHistory();
        Assert.AreEqual((false, false), states[^1]);

        box.ReplaceSelection("c");
        Assert.AreEqual((true, false), states[^1]);
        box.Document = new EditableTextDocument("other");
        Assert.AreEqual((false, false), states[^1]);
        Assert.AreEqual((box.CanUndo, box.CanRedo), states[^1]);
    }
}
