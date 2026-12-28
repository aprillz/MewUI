using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;

namespace MewUI.Headless.Test;

[TestClass]
[DoNotParallelize]
public sealed class HotReloadPropertyTests
{
    private static readonly MewProperty<double> Value = RangeBase.ValueProperty;

    private static StyleSheet Sheet(double value)
    {
        var sheet = new StyleSheet();
        sheet.Define<Slider>(new Style(typeof(Slider)) { Setters = [Setter.Create(Value, value)] });
        return sheet;
    }

    private static Slider Styled(double value) => new() { Maximum = 100, StyleSheet = Sheet(value) };

    private static void WithSlider(Action<Window, Slider> run)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var old = Styled(10);
            var window = new Window { WindowSize = WindowSize.Fixed(420, 220), Content = old };
            try
            {
                window.Show();
                window.PerformLayout();
                HotReloadState.RecordDefaults(window);
                AssertValue(old, 10, ValueSource.Style);
                run(window, old);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Slider Replace(Window window, double style, Action<Slider>? configure = null)
    {
        Application.Current.InvalidateStyleCachesForHotReload();
        HotReloadState.Rebuild(window, () =>
        {
            var next = Styled(style);
            window.Content = next;
            configure?.Invoke(next);
        });
        Application.Current.RefreshStylesAfterHotReload();
        return (Slider)window.Content!;
    }

    private static void AssertValue(Slider slider, double expected, ValueSource source)
    {
        Assert.AreEqual(expected, slider.Value);
        Assert.AreEqual(source, slider.PropertyStore.GetSource(Value.Id));
        Assert.AreEqual(source == ValueSource.Local, slider.PropertyStore.HasValue(Value.Id, ValueSource.Local));
    }

    [TestMethod]
    [DataRow(10d)]
    [DataRow(30d)]
    public void RuntimeStyleSwap_NeverPinsTheOldStyle(double nextStyle)
    {
        WithSlider((window, old) =>
        {
            old.StyleSheet = Sheet(70);
            AssertValue(old, 70, ValueSource.Style);
            var next = Replace(window, nextStyle);
            AssertValue(next, nextStyle, ValueSource.Style);
            next.StyleSheet = Sheet(40);
            AssertValue(next, 40, ValueSource.Style);
        });
    }

    [TestMethod]
    [DataRow(70d, 30d)]
    [DataRow(70d, 70d)]
    [DataRow(10d, 30d)]
    [DataRow(0d, 10d)]
    public void LocalEdit_EvenWhenEqualToStyle_SurvivesUntilCleared(double edit, double nextStyle)
    {
        WithSlider((window, old) =>
        {
            old.Value = edit;
            AssertValue(old, edit, ValueSource.Local);
            var next = Replace(window, nextStyle);
            AssertValue(next, edit, ValueSource.Local);
            next.StyleSheet = Sheet(40);
            AssertValue(next, edit, ValueSource.Local);
            next = Replace(window, 60);
            AssertValue(next, edit, ValueSource.Local);
            next.ClearLocalValue(Value);
            AssertValue(next, 60, ValueSource.Style);
            AssertValue(Replace(window, 50), 50, ValueSource.Style);
        });
    }

    [TestMethod]
    [DataRow((int)ValueSource.ElementTrigger)]
    [DataRow((int)ValueSource.TemplateTrigger)]
    public void OldTriggerIsNotAnEdit_AndLocalStillOutranksNewTrigger(int slot)
    {
        WithSlider((window, old) =>
        {
            var source = (ValueSource)slot;
            old.PropertyStore.SetValue(Value, 70d, source);
            AssertValue(old, 70, source);
            var fresh = Replace(window, 10);
            AssertValue(fresh, 10, ValueSource.Style);
            fresh.Value = 63;
            var next = Replace(window, 35, slider => slider.PropertyStore.SetValue(Value, 80d, source));
            AssertValue(next, 63, ValueSource.Local);
            next.ClearLocalValue(Value);
            AssertValue(next, 80, source);
            next.PropertyStore.ClearSource(Value.Id, source);
            AssertValue(next, 35, ValueSource.Style);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Animation_OnlyTheEditedBaseCanTransfer(bool edited)
    {
        WithSlider((window, old) =>
        {
            if (edited) old.Value = 85;
            old.PropertyStore.SetAnimatedValue(Value.Id, 53d);
            Assert.AreEqual(53d, old.Value);
            var candidate = HotReloadProperty.Capture(old, Value);
            Assert.IsTrue(candidate.IsAnimated);
            Assert.AreEqual(edited ? 85d : 10d, candidate.RawValue);
            var next = Replace(window, edited ? 30 : 10);
            AssertValue(next, edited ? 85 : 10, edited ? ValueSource.Local : ValueSource.Style);
            Assert.IsFalse(HotReloadProperty.Capture(next, Value).IsAnimated);
        });
    }

    [TestMethod]
    public void NewLocalInitializer_MatchingTheOldStyleStillWins()
    {
        WithSlider((window, old) =>
        {
            old.Value = 70;
            var next = Replace(window, 30, s => s.Value = 10);
            AssertValue(next, 10, ValueSource.Local);
            next.Value = 95;
            AssertValue(Replace(window, 10), 10, ValueSource.Style);
        });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NewBinding_EvenBehindATrigger_OwnsTheValue(bool masked)
    {
        WithSlider((window, old) =>
        {
            old.Value = 70;
            var model = new ObservableValue<double>(10);
            var next = Replace(window, 30, slider =>
            {
                slider.SetBinding(Value, model);
                if (masked) slider.PropertyStore.SetElementTrigger(Value, 42d);
            });
            AssertValue(next, masked ? 42 : 10, masked ? ValueSource.ElementTrigger : ValueSource.Binding);
            Assert.AreEqual(10d, model.Value);
            model.Value = 65;
            if (masked)
            {
                AssertValue(next, 42, ValueSource.ElementTrigger);
                next.PropertyStore.ClearSource(Value.Id, ValueSource.ElementTrigger);
            }
            AssertValue(next, 65, ValueSource.Binding);
            next.ClearBinding(Value);
            AssertValue(next, 30, ValueSource.Style);
        });
    }

    [TestMethod]
    public void OldBindingSlotMaskedByLocal_DoesNotLeakIntoUnboundControl()
    {
        WithSlider((window, old) =>
        {
            old.PropertyStore.SetBinding(Value, 50d);
            old.Value = 75;
            AssertValue(old, 75, ValueSource.Local);
            Assert.IsTrue(HotReloadProperty.Capture(old, Value).IsBound);
            AssertValue(Replace(window, 10), 10, ValueSource.Style);
        });
    }

    [TestMethod]
    public void CoercionUsesRawCandidates_AndDetectsChangedInitializersHiddenByTheSameLimit()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var old = new Slider { Maximum = 50, Value = 75 };
            var root = new Border { Child = old };
            HotReloadState.RecordDefaults(root);
            old.Value = 95;
            Assert.AreEqual(50d, old.Value);
            var next = new Slider { Maximum = 80, Value = 75 };
            HotReloadState.Rebuild(root, () => root.Child = next);
            AssertValue(next, 80, ValueSource.Local);
            next.Maximum = 100;
            Assert.AreEqual(95d, next.Value);

            var changed = new Slider { Maximum = 75, Value = 90 };
            HotReloadState.Rebuild(root, () => root.Child = changed);
            AssertValue(changed, 75, ValueSource.Local);
            changed.Maximum = 100;
            Assert.AreEqual(90d, changed.Value);
        });
    }

    [TestMethod]
    [DataRow((int)ValueSource.Style)]
    [DataRow((int)ValueSource.ElementTrigger)]
    [DataRow((int)ValueSource.TemplateTrigger)]
    public void TransientValues_DoNotBecomeLocalOnTogglesNumbersOrExpanders(int slot)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            CheckBox check = null!;
            ToggleButton button = null!;
            ToggleSwitch toggle = null!;
            Expander expander = null!;
            NumericUpDown number = null!;
            StackPanel Create() => new StackPanel().Children(
                check = new CheckBox { IsThreeState = true }, button = new ToggleButton(),
                toggle = new ToggleSwitch(), expander = new Expander(), number = new NumericUpDown { Maximum = 100 });
            var root = new Border { Child = Create() };
            HotReloadState.RecordDefaults(root);
            var source = (ValueSource)slot;
            check.PropertyStore.SetValue(CheckBox.IsCheckedProperty, null, source);
            toggle.PropertyStore.SetValue(ToggleBase.IsCheckedProperty, true, source);
            button.PropertyStore.SetValue(ToggleBase.IsCheckedProperty, true, source);
            expander.PropertyStore.SetValue(Expander.IsExpandedProperty, false, source);
            number.PropertyStore.SetValue(Value, 58d, source);
            Assert.IsNull(check.IsChecked);
            Assert.IsTrue(toggle.IsChecked && button.IsChecked && !expander.IsExpanded);
            Assert.AreEqual(58d, number.Value);
            HotReloadState.Rebuild(root, () => root.Child = Create());
            Assert.IsFalse(check.IsChecked);
            Assert.IsFalse(toggle.IsChecked || button.IsChecked || !expander.IsExpanded);
            Assert.AreEqual(0d, number.Value);
            Assert.IsFalse(check.PropertyStore.HasValue(CheckBox.IsCheckedProperty.Id, ValueSource.Local));
            Assert.IsFalse(toggle.PropertyStore.HasValue(ToggleBase.IsCheckedProperty.Id, ValueSource.Local));
            Assert.IsFalse(button.PropertyStore.HasValue(ToggleBase.IsCheckedProperty.Id, ValueSource.Local));
            Assert.IsFalse(expander.PropertyStore.HasValue(Expander.IsExpandedProperty.Id, ValueSource.Local));
            Assert.IsFalse(number.PropertyStore.HasValue(Value.Id, ValueSource.Local));
        });
    }

    [TestMethod]
    [DataRow(nameof(ListBox), false)]
    [DataRow(nameof(ListBox), true)]
    [DataRow(nameof(ComboBox), false)]
    [DataRow(nameof(ComboBox), true)]
    [DataRow(nameof(GridView), false)]
    [DataRow(nameof(GridView), true)]
    public void SelectionStylesApplyAfterItemsAndSurviveARebuild(string control, bool byItem)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            switch (control)
            {
                case nameof(ListBox):
                    Run(items => new ListBox { ItemsSource = items }, ListBox.SelectedIndexProperty, ListBox.SelectedItemProperty);
                    break;
                case nameof(ComboBox):
                    Run(items => new ComboBox { ItemsSource = items }, ComboBox.SelectedIndexProperty, ComboBox.SelectedItemProperty);
                    break;
                case nameof(GridView):
                    Run(items => new GridView { ItemsSource = items }, GridView.SelectedIndexProperty, GridView.SelectedItemProperty);
                    break;
            }
        });

        void Run<T>(Func<ISelectableItemsView, T> create, MewProperty<int> index, MewProperty<object?> item)
            where T : Control
        {
            string[] names = ["A", "B", "C"];
            StyleSheet SelectionStyle(int initial)
            {
                var sheet = new StyleSheet();
                sheet.Define<T>(new Style(typeof(T))
                {
                    Setters = [byItem ? Setter.Create(item, (object?)names[initial]) : Setter.Create(index, initial)],
                });
                return sheet;
            }

            var first = create(ItemsView.Create(names));
            var window = new Window { WindowSize = WindowSize.Fixed(420, 220), Content = first };
            MewProperty selected = byItem ? item : index;
            try
            {
                window.Show();
                window.PerformLayout();
                HotReloadState.RecordDefaults(window);
                first.StyleSheet = SelectionStyle(1);
                Assert.AreEqual("B", first.GetValue(item));
                Assert.AreEqual(ValueSource.Style, first.PropertyStore.GetSource(selected.Id));

                T Rebuild(int initial)
                {
                    var next = create(ItemsView.Create(names));
                    next.StyleSheet = SelectionStyle(initial);
                    HotReloadState.Rebuild(window, () => window.Content = next);
                    window.RefreshStyles(scope: null, animate: false);
                    return next;
                }

                var second = Rebuild(2);
                Assert.AreEqual("C", second.GetValue(item));
                Assert.AreEqual(ValueSource.Style, second.PropertyStore.GetSource(selected.Id));
                second.SetCurrentValue(index, 0);

                names = ["B", "A", "C"];
                var third = Rebuild(0);
                Assert.AreEqual(1, third.GetValue(index));
                Assert.AreEqual("A", third.GetValue(item));
                Assert.AreEqual(ValueSource.Local, third.PropertyStore.GetSource(selected.Id));
                if (byItem) third.ClearLocalValue(item);
                else third.ClearLocalValue(index);
                Assert.AreEqual("B", third.GetValue(item));
                Assert.AreEqual(ValueSource.Style, third.PropertyStore.GetSource(selected.Id));
            }
            finally
            {
                window.Close();
            }
        }
    }

    [TestMethod]
    public void ExplicitNullIsAnEdit_AndClearingItRevealsTheNewStyle()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            static CheckBox Create(bool style)
            {
                var box = new CheckBox { IsThreeState = true };
                box.PropertyStore.SetStyle(CheckBox.IsCheckedProperty, style);
                return box;
            }
            var first = Create(false);
            var root = new Border { Child = first };
            HotReloadState.RecordDefaults(root);
            first.IsChecked = null;
            var next = Create(true);
            HotReloadState.Rebuild(root, () => root.Child = next);
            Assert.IsNull(next.IsChecked);
            next.ClearLocalValue(CheckBox.IsCheckedProperty);
            Assert.IsTrue(next.IsChecked);
        });
    }
}
