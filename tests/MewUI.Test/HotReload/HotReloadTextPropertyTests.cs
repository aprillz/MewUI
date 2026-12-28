using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.HotReload;

[TestClass]
public sealed class HotReloadTextPropertyTests
{
    private static TextBase Editor(bool multi) => multi ? new MultiLineTextBox() : new TextBox();

    private static MewProperty<string> Property(bool multi) => multi ? MultiLineTextBox.TextProperty : TextBox.TextProperty;

    private static string Text(TextBase box) => box is TextBox single ? single.Text : ((MultiLineTextBox)box).Text;

    private static void Transfer(TextBase first, HotReloadText? original, TextBase next)
        => HotReloadText.Capture(first, original)!.Restore(next, original, HotReloadText.CaptureBaseline(next, original));

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NormalizedStyleOrTriggerTextIsNeverADocumentEdit(bool multi)
    {
        var property = Property(multi);
        foreach (var source in new[] { ValueSource.Style, ValueSource.ElementTrigger, ValueSource.TemplateTrigger })
        {
            var first = Editor(multi);
            var original = HotReloadText.CaptureBaseline(first);
            first.PropertyStore.SetValue(property, "a\r\nb", source);
            Assert.AreNotEqual(first.GetValue(property), Text(first));

            var next = Editor(multi);
            next.PropertyStore.SetStyle(property, "updated");
            Transfer(first, original, next);

            Assert.AreEqual("updated", Text(next));
            Assert.AreEqual(ValueSource.Style, next.PropertyStore.GetSource(property.Id));
        }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void DraftWinsOverChangedStyleWithAndWithoutATextListener(bool multi, bool listen)
    {
        var property = Property(multi);
        var first = Editor(multi);
        first.PropertyStore.SetStyle(property, "한글");
        var original = HotReloadText.CaptureBaseline(first);
        if (listen)
        {
            first.TextChanged += _ => { };
        }
        first.AppendText("🐱");
        first.MoveCaret(2, extendSelection: true);
        Assert.AreEqual(listen ? "한글🐱" : "한글", first.GetValue(property));

        var next = Editor(multi);
        next.PropertyStore.SetElementTrigger(property, "new");
        Transfer(first, original, next);

        Assert.AreEqual(("한글🐱", 2, 2), (Text(next), next.SelectionLength, next.CaretPosition));
        Assert.AreEqual(ValueSource.Local, next.PropertyStore.GetSource(property.Id));
        next.ClearLocalValue(property);
        Assert.AreEqual("new", Text(next));
    }

    [TestMethod]
    [DoNotParallelize]
    public void ADocumentDraftSurvivesTheFirstStyleResolutionAndThePostReloadRefresh()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var first = new TextBox();
        first.PropertyStore.SetStyle(TextBox.TextProperty, "seed");
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText(" draft");
        first.Select(5, 5);

        var next = new TextBox();
        Transfer(first, original, next);
        var sheet = new StyleSheet();
        sheet.Define<TextBox>(new Style(typeof(TextBox))
        {
            Setters = [Setter.Create(TextBox.TextProperty, "new default")],
        });
        var window = HeadlessWindow.Create();
        window.StyleSheet = sheet;
        window.Content = next;
        window.PerformLayout();
        window.RefreshStyles(scope: null, animate: false);

        Assert.AreEqual(("seed draft", "draft"), (next.Text, next.SelectedText));
        next.ClearLocalValue(TextBox.TextProperty);
        Assert.AreEqual("new default", next.Text);
    }

    [TestMethod]
    public void EqualDraftOwnsFutureStylesButANewExplicitEmptyInitializerWins()
    {
        var first = new TextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText("draft");

        var styled = new TextBox();
        styled.PropertyStore.SetStyle(TextBox.TextProperty, "draft");
        Transfer(first, original, styled);
        styled.PropertyStore.SetStyle(TextBox.TextProperty, "replacement");
        Assert.AreEqual("draft", styled.Text);

        var local = new TextBox { Text = string.Empty };
        Assert.AreNotSame(original, HotReloadText.CaptureBaseline(local, original));
        Transfer(first, original, local);
        Assert.AreEqual(string.Empty, local.Text);
    }

    [TestMethod]
    public void ChangedRawInitializerAndDirectlyPopulatedDocumentAreProtected()
    {
        var first = new MultiLineTextBox { Text = "a\r\nb" };
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText(" edit");
        var next = new MultiLineTextBox { Text = "a\nb" };
        Transfer(first, original, next);
        Assert.AreEqual("a\nb", next.Text);

        var plain = new MultiLineTextBox();
        var baseline = HotReloadText.CaptureBaseline(plain);
        plain.AppendText("user");
        var initialized = new MultiLineTextBox();
        initialized.AppendText("builder");
        Transfer(plain, baseline, initialized);
        Assert.AreEqual("builder", initialized.Text);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnimationFramesNeverReplaceTheUnderlyingLocalTextAndCaret(bool edited)
    {
        var first = new TextBox { Text = "seed", CaretPosition = 1 };
        var original = HotReloadText.CaptureBaseline(first);
        if (edited)
        {
            first.SetCurrentValue(TextBox.TextProperty, "draft");
            first.CaretPosition = 4;
        }
        first.PropertyStore.SetAnimatedValue(TextBox.TextProperty.Id, "frame");
        first.PropertyStore.SetAnimatedValue(TextBase.CaretPositionProperty.Id, 2);
        Assert.AreEqual(("frame", 2), (first.Text, first.CaretPosition));

        var next = new TextBox { Text = "seed", CaretPosition = 1 };
        Transfer(first, original, next);
        Assert.AreEqual(edited ? ("draft", 4) : ("seed", 1), (next.Text, next.CaretPosition));
    }

    [TestMethod]
    public void ATriggerCannotHideABindingFromTheDraftGuard()
    {
        var first = new TextBox();
        var original = HotReloadText.CaptureBaseline(first);
        first.AppendText("draft");
        var next = new TextBox();
        var source = new ObservableValue<string>("source");
        next.SetBinding(TextBox.TextProperty, source, BindingMode.TwoWay);
        next.PropertyStore.SetElementTrigger(TextBox.TextProperty, "trigger");

        Transfer(first, original, next);

        Assert.AreEqual(("trigger", "source"), (next.Text, source.Value));
        next.PropertyStore.ClearSource(TextBox.TextProperty.Id, ValueSource.ElementTrigger);
        Assert.AreEqual("source", next.Text);
    }

    [TestMethod]
    [DataRow(2)]
    [DataRow(3)]
    public void OnlyEditedSelectionOverridesTheRebuiltStyleCaret(int styled)
    {
        var property = TextBase.CaretPositionProperty;
        var first = new TextBox { Text = "hello" };
        first.PropertyStore.SetStyle(property, 1);
        var original = HotReloadText.CaptureBaseline(first);
        first.PropertyStore.SetElementTrigger(property, 4);
        var next = new TextBox { Text = "hello" };
        next.PropertyStore.SetStyle(property, styled);
        Transfer(first, original, next);
        Assert.AreEqual(styled, next.CaretPosition);
        Assert.AreEqual(ValueSource.Style, next.PropertyStore.GetSource(property.Id));

        first.Select(1, 2);
        Transfer(first, original, next);
        Assert.AreEqual(("el", 3), (next.SelectedText, next.CaretPosition));
        Assert.AreEqual(ValueSource.Local, next.PropertyStore.GetSource(property.Id));
        next.ClearLocalValue(property);
        Assert.AreEqual(styled, next.CaretPosition);
    }

    [TestMethod]
    public void ChangedRawCaretInitializerWinsEvenAtTheSameCoercedPosition()
    {
        var property = TextBase.CaretPositionProperty;
        var first = new TextBox { Text = "seed" };
        first.SetValue(property, 10);
        var original = HotReloadText.CaptureBaseline(first);
        first.Select(1, 2);
        var next = new TextBox { Text = "seed" };
        next.SetValue(property, 11);
        Transfer(first, original, next);

        Assert.AreEqual((4, 0), (next.CaretPosition, next.SelectionLength));
        next.Text = "long enough!";
        Assert.AreEqual(11, next.CaretPosition);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ShorterDraftDoesNotPromoteOrReplaceTheRawCaretCandidate(bool local)
    {
        var property = TextBase.CaretPositionProperty;
        var source = local ? ValueSource.Local : ValueSource.Style;
        var first = new TextBox { Text = "seed" };
        var original = HotReloadText.CaptureBaseline(first);
        first.Text = "x";
        var next = new TextBox { Text = "seed" };
        next.PropertyStore.SetValue(property, 4, source);
        Transfer(first, original, next);

        Assert.AreEqual(("x", 1), (next.Text, next.CaretPosition));
        Assert.AreEqual(source, next.PropertyStore.GetSource(property.Id));
        next.Text = "longer";
        Assert.AreEqual(4, next.CaretPosition);
    }
}
