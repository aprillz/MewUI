using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

[TestClass]
[DoNotParallelize]
public sealed class ControlBindingCommitTests
{
    private static Window Host(Element content)
    {
        var window = HeadlessWindow.Create(1400, 400);
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    [TestMethod]
    public void CheckBoxToggle_CommitsWithoutRemovingBinding()
    {
        var source = new ObservableValue<bool?>(false);
        var checkBox = new CheckBox();
        checkBox.SetBinding(CheckBox.IsCheckedProperty, source);

        checkBox.Toggle();

        Assert.IsTrue(source.Value.GetValueOrDefault());
        Assert.IsTrue(checkBox.HasPropertyBinding(CheckBox.IsCheckedProperty.Id));
    }

    [TestMethod]
    public void CheckBoxToggle_UpdatesSourceBeforeCheckedChanged()
    {
        var source = new ObservableValue<bool?>(false);
        var checkBox = new CheckBox();
        checkBox.SetBinding(CheckBox.IsCheckedProperty, source);

        bool? sourceDuringEvent = null;
        checkBox.CheckedChanged += _ => sourceDuringEvent = source.Value;

        checkBox.Toggle();

        Assert.IsTrue(sourceDuringEvent.GetValueOrDefault());
        Assert.IsTrue(source.Value.GetValueOrDefault());
        Assert.IsTrue(checkBox.IsChecked.GetValueOrDefault());
    }

    [TestMethod]
    public void ToggleButtonAccessKey_CommitsWithoutRemovingBinding()
    {
        var source = new ObservableValue<bool>(false);
        var toggle = new ToggleButton();
        toggle.SetBinding(ToggleBase.IsCheckedProperty, source);

        toggle.OnAccessKey();

        Assert.IsTrue(source.Value);
        Assert.IsTrue(toggle.HasPropertyBinding(ToggleBase.IsCheckedProperty.Id));
    }

    [TestMethod]
    public void ExpanderAccessKey_CommitsWithoutRemovingBinding()
    {
        var source = new ObservableValue<bool>(true);
        var expander = new Expander();
        expander.SetBinding(Expander.IsExpandedProperty, source);

        expander.OnAccessKey();

        Assert.IsFalse(source.Value);
        Assert.IsTrue(expander.HasPropertyBinding(Expander.IsExpandedProperty.Id));
    }

    [TestMethod]
    public void DropDownKeys_CommitTheOpenState()
    {
        foreach (var control in new PopupOwnerBase[] { new ComboBox().Items("a", "b"), new DatePicker(), new ColorPicker() })
        {
            string name = control.GetType().Name;
            var source = new ObservableValue<bool>(false);
            control.SetBinding(PopupOwnerBase.IsDropDownOpenProperty, source, BindingMode.TwoWay);
            var window = Host(control);

            control.RaiseKeyDown(new KeyEventArgs(Key.Space, 0));
            Assert.IsTrue(source.Value, $"{name} opened without telling the source");

            control.RaiseKeyDown(new KeyEventArgs(Key.Escape, 0));
            Assert.IsFalse(source.Value, $"{name} closed without telling the source");
            window.Close();
        }
    }

    [TestMethod]
    public void DropDownButtonAccessKey_CommitsTheOpenState()
    {
        var source = new ObservableValue<bool>(false);
        var button = new DropDownButton { DropDownMenu = new Menu().Item(new Command("test.item", "Item")) };
        button.SetBinding(DropDownButton.IsDropDownOpenProperty, source, BindingMode.TwoWay);
        var window = Host(button);

        button.OnAccessKey();

        Assert.IsTrue(source.Value);
        window.Close();
    }

    [TestMethod]
    public void CalendarKeys_CommitTheDateAndTheShownMonth()
    {
        var selected = new ObservableValue<DateTime?>(new DateTime(2024, 5, 31));
        var shown = new ObservableValue<DateTime>(new DateTime(2024, 5, 1));
        var calendar = new Calendar();
        calendar.SetBinding(Calendar.SelectedDateProperty, selected, BindingMode.TwoWay);
        calendar.SetBinding(Calendar.DisplayDateProperty, shown, BindingMode.TwoWay);
        var window = Host(calendar);

        calendar.RaiseKeyDown(new KeyEventArgs(Key.Right, 0));
        Assert.AreEqual(new DateTime(2024, 6, 1), selected.Value);
        Assert.AreEqual(6, shown.Value.Month);

        selected.Value = new DateTime(2020, 2, 2);
        Assert.AreEqual(2020, calendar.DisplayDate.Year);
        Assert.AreEqual(2024, shown.Value.Year, "a date from the source is not a navigation of the user");
        window.Close();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CalendarDate_IsBoundBothWaysByDefault(bool converts)
    {
        var start = new DateTime(2026, 5, 5);
        var selected = new ObservableValue<DateTime?>(start);
        var calendar = new Calendar();
        if (converts)
        {
            calendar.BindSelectedDate(selected, static date => date, static date => date);
        }
        else
        {
            calendar.BindSelectedDate(selected);
        }

        var window = Host(calendar);

        calendar.RaiseKeyDown(new KeyEventArgs(Key.Right, 0));
        Assert.AreEqual(start.AddDays(1), selected.Value, "a key");

        calendar.SelectedDate = start.AddDays(7);
        Assert.AreEqual(start.AddDays(7), selected.Value, "an assignment");

        selected.Value = start;
        Assert.AreEqual(start, calendar.SelectedDate, "the binding ended");
        window.Close();
    }

    [TestMethod]
    public void NavigationViewToggle_CommitsThePaneState()
    {
        var source = new ObservableValue<bool>(true);
        var view = new NavigationView();
        view.SetBinding(NavigationView.IsPaneOpenProperty, source, BindingMode.TwoWay);
        var window = Host(view);
        bool before = source.Value;

        var toggle = (Button)VisualTree.Find(view, element => element is Button)!;
        window.SendClick(toggle.CenterOf());

        Assert.AreEqual(view.IsPaneOpen, source.Value);
        Assert.AreNotEqual(before, source.Value);
        window.Close();
    }

    [TestMethod]
    public void NumericUpDownStep_CommitsNormalizedValue()
    {
        var source = new ObservableValue<double>(1);
        var numeric = new NumericUpDown { Minimum = 0, Maximum = 10, SmallChange = 20 };
        numeric.SetBinding(RangeBase.ValueProperty, source);

        numeric.StepUp();

        Assert.AreEqual(10, source.Value);
        Assert.AreEqual(10, numeric.Value);
        Assert.IsTrue(numeric.HasPropertyBinding(RangeBase.ValueProperty.Id));
    }

    [TestMethod]
    public void TextBoxDocumentEdit_CommitsWithoutRemovingBinding()
    {
        var source = new ObservableValue<string>("a");
        var textBox = new TextBox();
        textBox.SetBinding(TextBox.TextProperty, source);

        textBox.AppendText("b");

        Assert.AreEqual("ab", source.Value);
        Assert.AreEqual("ab", textBox.Text);
        Assert.IsTrue(textBox.HasPropertyBinding(TextBox.TextProperty.Id));
    }
}
