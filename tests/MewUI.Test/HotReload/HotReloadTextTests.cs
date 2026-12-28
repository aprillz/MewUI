using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;
using Aprillz.MewUI.Text;
using Aprillz.MewUI.Text.Editing;

namespace MewUI.Test.HotReload;

[TestClass]
public sealed class HotReloadTextTests
{
    [TestMethod]
    public void UnboundInput_RestoresDocumentEditsAndSelectionAcrossRepeatedBuilds()
    {
        var first = new TextBox { Text = "seed" };
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText(" draft");
        first.Select(5, 5);

        var second = new TextBox { Text = "seed" };
        var rebuilt = HotReloadText.CaptureBaseline(second);
        HotReloadText.Capture(first)!.Restore(second, original, rebuilt);
        Assert.AreEqual(("seed draft", "draft", 10), (second.Text, second.SelectedText, second.CaretPosition));

        var third = new TextBox { Text = "seed" };
        HotReloadText.Capture(second)!.Restore(third, rebuilt, HotReloadText.CaptureBaseline(third));
        Assert.AreEqual(("seed draft", "draft", 10), (third.Text, third.SelectedText, third.CaretPosition));
    }

    [TestMethod]
    public void MultiLineInput_PreservesTheActiveEndOfABackwardSelection()
    {
        var first = new MultiLineTextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText("one\ntwo");
        first.MoveCaret(7, extendSelection: false);
        first.MoveCaret(2, extendSelection: true);

        var second = new MultiLineTextBox();
        HotReloadText.Capture(first)!.Restore(second, original, HotReloadText.CaptureBaseline(second));

        Assert.AreEqual(("one\ntwo", "e\ntwo", 2), (second.Text, second.SelectedText, second.CaretPosition));
        second.MoveCaret(4, extendSelection: true);
        Assert.AreEqual("two", second.SelectedText);
    }

    [TestMethod]
    public void ChangedOrUnknownDefault_KeepsTheRebuiltValue()
    {
        var first = new TextBox { Text = "before" };
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = "draft";
        var live = HotReloadText.Capture(first)!;
        var second = new TextBox { Text = "after", CaretPosition = 3 };

        live.Restore(second, original, HotReloadText.CaptureBaseline(second));
        Assert.AreEqual(("after", 3), (second.Text, second.CaretPosition));

        var unknown = new TextBox();
        live.Restore(unknown, null, HotReloadText.CaptureBaseline(unknown));
        Assert.AreEqual(string.Empty, unknown.Text);
    }

    [TestMethod]
    public void EqualBoundText_RecoversTheCaretWithoutWritingTheText()
    {
        var source = new ObservableValue<string>("hello");
        var first = new TextBox();
        first.SetBinding(TextBox.TextProperty, source);
        var original = HotReloadText.CaptureBaseline(first);
        first.CaretPosition = 3;
        var second = new TextBox();
        second.SetBinding(TextBox.TextProperty, source);
        int edits = 0;
        second.TextChanged += _ => edits++;

        HotReloadText.Capture(first, original)!.Restore(second, original, HotReloadText.CaptureBaseline(second, original));

        Assert.AreEqual((3, 0, 0), (second.CaretPosition, second.SelectionLength, edits));
        source.Value = "updated";
        Assert.AreEqual("updated", second.Text);
    }

    [TestMethod]
    public void NewBinding_ProtectsTheSourceEvenWhenItMatchesTheOldDefault()
    {
        var first = new TextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = "draft";
        var second = new TextBox();
        var source = new ObservableValue<string>(string.Empty);
        second.SetBinding(TextBox.TextProperty, source);

        HotReloadText.Capture(first)!.Restore(second, original, HotReloadText.CaptureBaseline(second));

        Assert.AreEqual((string.Empty, string.Empty), (second.Text, source.Value));
        second.AppendText("edit");
        Assert.AreEqual("edit", source.Value);
    }

    [TestMethod]
    public void RemovingABinding_DoesNotCarryItsLastValueIntoAnUnboundEditor()
    {
        var first = new MultiLineTextBox();
        var source = new ObservableValue<string>("initial");
        first.SetBinding(MultiLineTextBox.TextProperty, source);
        var original = HotReloadText.CaptureBaseline(first);
        source.Value = "external update";
        var second = new MultiLineTextBox { Text = "initial" };

        HotReloadText.Capture(first)!.Restore(second, original, HotReloadText.CaptureBaseline(second));

        Assert.AreEqual("initial", second.Text);
    }

    [TestMethod]
    public void SuppliedDocuments_AreNeverOverwrittenByADraft()
    {
        var first = new MultiLineTextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = "draft";
        var live = HotReloadText.Capture(first)!;

        var direct = new MultiLineTextBox(new EditableTextDocument());
        var assigned = new MultiLineTextBox { Document = new EditableTextDocument() };
        var bound = new MultiLineTextBox();
        var source = new ObservableValue<EditableTextDocument>(new EditableTextDocument());
        bound.SetBinding(MultiLineTextBox.DocumentProperty, source);
        foreach (var box in new[] { direct, assigned, bound })
        {
            var document = box.Document;
            live.Restore(box, original, HotReloadText.CaptureBaseline(box));
            Assert.AreSame(document, box.Document);
            Assert.AreEqual(0, document.TextLength);
        }
    }

    [TestMethod]
    public void NewCaretDefaultAndTwoWayCaretBinding_TakePrecedence()
    {
        var first = new TextBox { Text = "hello" };
        var original = HotReloadText.CaptureBaseline(first);
        first.SelectAll();
        var live = HotReloadText.Capture(first)!;
        var next = new TextBox { Text = "hello", CaretPosition = 3 };
        live.Restore(next, original, HotReloadText.CaptureBaseline(next));
        Assert.AreEqual((3, 0), (next.CaretPosition, next.SelectionLength));

        var source = new ObservableValue<int>(0);
        var bound = new TextBox { Text = "hello" };
        bound.SetBinding(TextBase.CaretPositionProperty, source, BindingMode.TwoWay);
        live.Restore(bound, original, HotReloadText.CaptureBaseline(bound));
        Assert.AreEqual((0, 0, 0), (bound.CaretPosition, bound.SelectionLength, source.Value));
    }

    [TestMethod]
    public void RebuiltEditor_RespectsNewInputConstraintsAndInterveningUpdates()
    {
        var first = new TextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = "draft";
        var live = HotReloadText.Capture(first)!;
        var shorter = new TextBox { MaxLength = 3 };
        live.Restore(shorter, original, HotReloadText.CaptureBaseline(shorter));
        Assert.AreEqual(string.Empty, shorter.Text);

        var readOnly = new TextBox { IsReadOnly = true };
        live.Restore(readOnly, original, HotReloadText.CaptureBaseline(readOnly));
        Assert.AreEqual(string.Empty, readOnly.Text);

        var changed = new TextBox();
        var rebuilt = HotReloadText.CaptureBaseline(changed);
        changed.Text = "from another control";
        live.Restore(changed, original, rebuilt);
        Assert.AreEqual("from another control", changed.Text);
    }

    [TestMethod]
    public void KoreanAndEmoji_KeepUtf16OffsetsAndSelectionDirection()
    {
        const string prefix = "🐱한";
        const string selected = "글😺";
        var first = new TextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText(prefix + selected + "끝");
        first.Select(prefix.Length, selected.Length);

        var second = new TextBox();
        HotReloadText.Capture(first)!.Restore(second, original, HotReloadText.CaptureBaseline(second));

        Assert.AreEqual((selected, 3, 3, 6), (second.SelectedText, second.SelectionStart, second.SelectionLength, second.CaretPosition));
        second.MoveCaret(prefix.Length + 1, extendSelection: true);
        Assert.AreEqual("글", second.SelectedText);
    }

    [TestMethod]
    public void ClearedDraft_ReplacesTheSelectedDefaultButAnExplicitlyEmptyNewDefaultWins()
    {
        var first = new MultiLineTextBox { Text = "default" };
        first.SelectAll();
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = string.Empty;
        var second = new MultiLineTextBox { Text = "default" };
        second.SelectAll();

        HotReloadText.Capture(first)!.Restore(second, original, HotReloadText.CaptureBaseline(second));

        Assert.AreEqual((string.Empty, 0, 0), (second.Text, second.SelectionLength, second.CaretPosition));
        first.AppendText("draft");
        var cleared = new MultiLineTextBox();
        HotReloadText.Capture(first)!.Restore(cleared, original, HotReloadText.CaptureBaseline(cleared));
        Assert.AreEqual(string.Empty, cleared.Text);
    }

    [TestMethod]
    public void EqualText_RestoringTwiceDoesNotRepeatSelectionChangesOrClearUndo()
    {
        var first = new MultiLineTextBox { Text = "same" };
        var original = HotReloadText.CaptureBaseline(first);
        first.Select(1, 2);
        var live = HotReloadText.Capture(first)!;
        var second = new MultiLineTextBox();
        second.AppendText("same");
        second.Select(0, 0);
        var rebuilt = HotReloadText.CaptureBaseline(second);
        int edits = 0;
        int selections = 0;
        second.TextChanged += _ => edits++;
        second.EditingStateChanged += () => selections++;

        live.Restore(second, original, rebuilt);
        live.Restore(second, original, rebuilt);

        Assert.AreEqual(("am", 0, 1), (second.SelectedText, edits, selections));
        Assert.IsTrue(second.CanUndo);
    }

    [TestMethod]
    public void LateSelectionAndUnknownBaseline_DoNotOverrideAnExplicitInitialSelection()
    {
        var first = new TextBox { Text = "hello" };
        var original = HotReloadText.CaptureBaseline(first);
        first.SelectAll();
        var live = HotReloadText.Capture(first)!;
        var second = new TextBox { Text = "hello" };
        var rebuilt = HotReloadText.CaptureBaseline(second);
        second.Select(1, 2);

        live.Restore(second, original, rebuilt);
        Assert.AreEqual(("el", 3), (second.SelectedText, second.CaretPosition));

        var third = new TextBox { Text = "hello", CaretPosition = 2 };
        live.Restore(third, null, HotReloadText.CaptureBaseline(third));
        Assert.AreEqual((2, 0), (third.CaretPosition, third.SelectionLength));
    }

    [TestMethod]
    public void BindingOrReadOnlyAppliedAfterTheBuild_StillProtectsTheNewEditor()
    {
        var first = new MultiLineTextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText("draft");
        var live = HotReloadText.Capture(first)!;
        var bound = new MultiLineTextBox();
        var rebuilt = HotReloadText.CaptureBaseline(bound);
        var source = new ObservableValue<string>(string.Empty);
        bound.SetBinding(MultiLineTextBox.TextProperty, source, BindingMode.OneWay);

        live.Restore(bound, original, rebuilt);
        Assert.AreEqual((string.Empty, string.Empty), (source.Value, bound.Text));
        source.Value = "updated";
        Assert.AreEqual("updated", bound.Text);

        var readOnly = new MultiLineTextBox();
        var readOnlyBaseline = HotReloadText.CaptureBaseline(readOnly);
        readOnly.IsReadOnly = true;
        live.Restore(readOnly, original, readOnlyBaseline);
        Assert.AreEqual(string.Empty, readOnly.Text);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("a\t\t\tb")]
    public void ShorterOrNormalizedDraft_DoesNotClampATwoWayCaretSource(string draft)
    {
        var first = new TextBox { AcceptTab = true, Text = "seed" };
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = draft;
        var second = new TextBox { Text = "seed" };
        var caret = new ObservableValue<int>(4);
        second.SetBinding(TextBase.CaretPositionProperty, caret, BindingMode.TwoWay);

        HotReloadText.Capture(first)!.Restore(second, original, HotReloadText.CaptureBaseline(second));

        Assert.AreEqual(("seed", 4, 4), (second.Text, second.CaretPosition, caret.Value));
        caret.Value = 1;
        Assert.AreEqual(1, second.CaretPosition);
    }

    [TestMethod]
    public void SharedEmptySnapshots_AreDistinctByEditorTypeAndOwnership()
    {
        var single = HotReloadText.CaptureBaseline(new TextBox());
        var multi = HotReloadText.CaptureBaseline(new MultiLineTextBox());
        Assert.AreSame(single, HotReloadText.Capture(new TextBox()));
        Assert.AreSame(multi, HotReloadText.Capture(new MultiLineTextBox()));
        Assert.AreNotSame(single, multi);
        Assert.AreNotSame(single, HotReloadText.CaptureBaseline(new TextBox { IsReadOnly = true }, single));
        Assert.AreNotSame(multi, HotReloadText.CaptureBaseline(new MultiLineTextBox(new EditableTextDocument()), multi));
    }

    [TestMethod]
    public void OnlyEquivalentBaselinesAreReused_WithoutPoolingApplicationText()
    {
        var first = new TextBox { Text = new string('x', 32) };
        var original = HotReloadText.CaptureBaseline(first);
        var second = new TextBox { Text = new string('x', 32) };
        Assert.AreNotSame(original, HotReloadText.CaptureBaseline(second));
        Assert.AreSame(original, HotReloadText.CaptureBaseline(second, original));
        Assert.AreSame(original, HotReloadText.Capture(first, original));
        Assert.AreNotSame(original, HotReloadText.CaptureBaseline(new MultiLineTextBox { Text = first.Text }, original));

        second.Select(1, 2);
        Assert.AreNotSame(original, HotReloadText.CaptureBaseline(second, original));
        second.Select(0, 0);
        second.Text = "different";
        Assert.AreNotSame(original, HotReloadText.CaptureBaseline(second, original));

        first.Text = "draft";
        var live = HotReloadText.Capture(first, original)!;
        Assert.AreNotSame(original, live);
        live.Restore(second, original, HotReloadText.CaptureBaseline(second, original));
        Assert.AreEqual("different", second.Text);
    }

    [TestMethod]
    [DoNotParallelize]
    public void UnchangedEditors_CaptureAndRestoreWithoutAllocatingOrReadingExternalText()
    {
        var single = new TextBox();
        var multi = new MultiLineTextBox();
        var document = new EditableTextDocument("external");
        var external = new MultiLineTextBox(document);
        var original = HotReloadText.CaptureBaseline(external);

        long Measure()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                var a = HotReloadText.CaptureBaseline(single);
                var b = HotReloadText.CaptureBaseline(multi);
                HotReloadText.Capture(single, a)!.Restore(single, a, a);
                HotReloadText.Capture(multi, b)!.Restore(multi, b, b);
                HotReloadText.Capture(external, original)!.Restore(external, original, original);
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        _ = Measure();
        // Reading Text now would have to materialize the changed document as a string.
        document.Insert(0, new string('z', 100_000));
        Assert.AreEqual(0L, Measure());
    }

    [TestMethod]
    public void ANewEditableRegionPolicy_CannotBeBypassedByAssigningTheWholeDraft()
    {
        var first = new MultiLineTextBox { Text = "protected" };
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = "draft";
        var second = new MultiLineTextBox { Text = "protected" };
        var rebuilt = HotReloadText.CaptureBaseline(second, original);
        second.EditableRegions = new ProtectedDocument();

        HotReloadText.Capture(first, original)!.Restore(second, original, rebuilt);

        Assert.AreEqual("protected", second.Text);
    }

    private sealed class ProtectedDocument : IEditableRegionProvider
    {
        public bool CanInsert(int offset) => false;

        public void GetDeletableRanges(TextRange range, IList<TextRange> output) { }
    }

    [TestMethod]
    public void PasswordsAndOtherControls_AreNotCapturedOrRestored()
    {
        var password = new PasswordBox { Password = "original" };
        Assert.IsNull(HotReloadText.Capture(password));
        Assert.IsNull(HotReloadText.CaptureBaseline(password));
        Assert.IsNull(HotReloadText.Capture(new TextBlock()));

        var first = new TextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = "draft";
        var live = HotReloadText.Capture(first)!;
        var different = new MultiLineTextBox();
        live.Restore(different, original, HotReloadText.CaptureBaseline(different));
        live.Restore(password, original, original);
        Assert.AreEqual(("original", string.Empty), (password.Password, different.Text));
    }
}
