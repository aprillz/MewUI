using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Binding;

/// <summary>
/// An assignment to a two-way bound property goes to the source and leaves the binding in place. The views a template
/// fills or empties are the exception, because they may still be bound to the item they showed before.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TwoWayAssignmentTests
{
    private static Window Show(Element content)
    {
        var window = HeadlessWindow.Create(300, 200);
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    [TestMethod]
    public void AnAssignmentInAChangeHandler_ReachesTheSource()
    {
        var source = new ObservableValue<double>(10);
        var slider = new Slider { Maximum = 100 };
        slider.SetBinding(RangeBase.ValueProperty, source);
        slider.ValueChanged += value =>
        {
            if (value > 50)
            {
                slider.Value = 50;
            }
        };

        source.Value = 80;
        Assert.AreEqual((50.0, 50.0), (slider.Value, source.Value));

        source.Value = 20;
        Assert.AreEqual(20.0, slider.Value, "the binding ended");
    }

    [TestMethod]
    public void AnAssignmentInAChangeHandler_EndsAOneWayBinding()
    {
        var source = new ObservableValue<double>(10);
        var slider = new Slider { Maximum = 100 };
        slider.SetBinding(RangeBase.ValueProperty, source, BindingMode.OneWay);
        slider.ValueChanged += value =>
        {
            if (value > 50)
            {
                slider.Value = 50;
            }
        };

        source.Value = 80;

        Assert.AreEqual((50.0, 80.0), (slider.Value, source.Value));
        Assert.IsFalse(slider.HasPropertyBinding(RangeBase.ValueProperty.Id));
    }

    [TestMethod]
    public void ABindingRemovedInAChangeHandler_LeavesNoValueBehind()
    {
        var source = new ObservableValue<double>(10);
        var slider = new Slider { Maximum = 100 };
        slider.SetBinding(RangeBase.ValueProperty, source);
        slider.ValueChanged += value =>
        {
            if (value == 30)
            {
                slider.ClearBinding(RangeBase.ValueProperty);
            }
        };

        slider.Value = 30;

        Assert.IsFalse(slider.HasBindingTargetValue(RangeBase.ValueProperty.Id));
        Assert.AreEqual(0.0, slider.Value);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AValueWrittenToATemplatePart_ReplacesThePartsOwnValue(bool fromInput)
    {
        var source = new ObservableValue<double>(10);
        Slider? part = null;
        var owner = new ProgressBar
        {
            Maximum = 100,
            Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
            {
                part = new Slider { Maximum = 100, Value = 70 };
                context.Bind(part, RangeBase.ValueProperty, RangeBase.ValueProperty, BindingMode.TwoWay);
                return part;
            }),
        };
        owner.SetBinding(RangeBase.ValueProperty, source, BindingMode.TwoWay);
        var window = Show(owner);
        Assert.AreEqual(70.0, part!.Value, "the part's own value wins until something is written to it");

        if (fromInput)
        {
            part.CommitFromAutomation(RangeBase.ValueProperty, 30.0);
        }
        else
        {
            part.Value = 30;
        }

        Assert.AreEqual((30.0, 30.0, 30.0), (part.Value, owner.Value, source.Value));

        source.Value = 40;
        Assert.AreEqual(40.0, part.Value, "the binding ended");
        window.Close();
    }

    private sealed class Meter : Control
    {
        public static readonly MewProperty<int> LevelProperty = MewProperty<int>.Register<Meter>(
            nameof(Level), 0, MewPropertyOptions.BindsTwoWayByDefault, null, null,
            static (self, _) => self.Validations++);

        public int Level
        {
            get => GetValue(LevelProperty);
            set => SetValue(LevelProperty, value);
        }

        public int Validations { get; set; }

        public int SourceChanges { get; set; }

        protected override void OnValueSourceChanged(MewProperty property)
        {
            base.OnValueSourceChanged(property);
            if (property == LevelProperty)
            {
                SourceChanges++;
            }
        }
    }

    [TestMethod]
    public void AnAssignedValue_IsValidatedOnce()
    {
        var source = new ObservableValue<int>(1);
        var meter = new Meter();
        meter.SetBinding(Meter.LevelProperty, source);
        meter.Validations = 0;

        meter.Level = 5;

        Assert.AreEqual((5, 1), (source.Value, meter.Validations));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void AnExceptionOfAChangeHandler_ReachesTheAssignment(bool boundToAnElement, bool primeSource)
    {
        var source = new ObservableValue<double>(10);
        var other = new Slider { Maximum = 100 };
        var slider = new Slider { Maximum = 100 };
        if (boundToAnElement)
        {
            slider.SetBinding(RangeBase.ValueProperty, other, RangeBase.ValueProperty, BindingMode.TwoWay);
            if (primeSource)
            {
                other.Value = 10;
            }
        }
        else
        {
            slider.SetBinding(RangeBase.ValueProperty, source);
        }

        slider.ValueChanged += _ => throw new NotSupportedException();

        Assert.ThrowsExactly<NotSupportedException>(() => slider.Value = 30);

        Assert.AreEqual((30.0, 30.0), (slider.Value, boundToAnElement ? other.Value : source.Value));
        Assert.IsNull(slider.GetBindingState(RangeBase.ValueProperty.Id)!.Value.Error, "the binding did its part");
    }

    [TestMethod]
    public void AChangeOfTheValueSource_IsReported()
    {
        Meter? part = null;
        var owner = new Meter
        {
            Template = new DelegateControlTemplate<Meter>((control, context) =>
            {
                part = new Meter { Level = 7 };
                context.Bind(part, Meter.LevelProperty, Meter.LevelProperty, BindingMode.TwoWay);
                return part;
            }),
        };
        var window = Show(owner);
        part!.SourceChanges = 0;

        part.CommitFromAutomation(Meter.LevelProperty, 9);

        Assert.AreEqual((9, 1), (part.Level, part.SourceChanges), "the part's own value gave way to the bound one");

        var unbound = new Meter();
        unbound.SetCurrentValue(Meter.LevelProperty, 0);
        Assert.AreEqual(1, unbound.SourceChanges, "the default gave way to a local value");
        window.Close();
    }

    [TestMethod]
    public void AChildTakenByAnotherHost_StaysInTheSource()
    {
        var child = new Label();
        var source = new ObservableValue<Element?>(child);
        var host = new ContentControl();
        host.SetBinding(ContentControl.ContentProperty, source, BindingMode.TwoWay);

        _ = new StackPanel().Children(child);

        Assert.IsNull(host.Content);
        Assert.AreSame(child, source.Value);
    }

    private sealed class Row
    {
        public required ObservableValue<string> Name { get; init; }

        public bool IsEditable { get; init; }
    }

    [TestMethod]
    [DataRow("assign in bind")]
    [DataRow("assign in unbind")]
    [DataRow("track in the context, assign in unbind")]
    public void AReusedRow_DoesNotWriteToTheItemItShowedBefore(string kind)
    {
        var rows = Enumerable.Range(0, 40)
            .Select(index => new Row { Name = new ObservableValue<string>("item " + index), IsEditable = index / 10 % 2 == 0 })
            .ToArray();
        var list = new ListBox
        {
            Height = 100,
            ItemsSource = ItemsView.Create(rows),
            ItemTemplate = new DelegateTemplate<Row>(
                build: _ => new TextBox(),
                bind: (view, row, _, context) =>
                {
                    var box = (TextBox)view;
                    if (kind == "track in the context, assign in unbind")
                    {
                        context.Bind(box, TextBox.TextProperty, row.Name);
                    }
                    else if (kind == "assign in bind" && !row.IsEditable)
                    {
                        box.Text = "read only";
                    }
                    else
                    {
                        box.BindText(row.Name);
                    }
                },
                unbind: (view, _, _, _) =>
                {
                    if (kind != "assign in bind")
                    {
                        ((TextBox)view).Text = "";
                    }
                }),
        };
        var window = Show(list);

        for (int index = 0; index < rows.Length; index++)
        {
            list.ScrollIntoView(index);
            window.PerformLayout();
        }

        for (int index = rows.Length - 1; index >= 0; index--)
        {
            list.ScrollIntoView(index);
            window.PerformLayout();
        }

        CollectionAssert.AreEqual(
            Enumerable.Range(0, rows.Length).Select(index => "item " + index).ToArray(),
            rows.Select(row => row.Name.Value).ToArray());

        Assert.IsTrue(list.TryGetContainer(1, out var container));
        var shown = (TextBox)VisualTree.Find(container!, element => element is TextBox)!;
        shown.Text = "edited";
        Assert.AreEqual("edited", rows[1].Name.Value, "an assignment outside the template reaches the item it shows");
        window.Close();
    }

    [TestMethod]
    public void AReusedRow_DoesNotWriteAPairedPropertyToTheItemItShowedBefore()
    {
        string[] choices = ["a", "b", "c"];
        var rows = Enumerable.Range(0, 40).Select(_ => new ObservableValue<object?>("c")).ToArray();
        var list = new ListBox
        {
            Height = 100,
            ItemsSource = ItemsView.Create(rows),
            ItemTemplate = new DelegateTemplate<ObservableValue<object?>>(
                build: _ => new ComboBox { ItemsSource = ItemsView.Create(choices) },
                bind: (view, row, index, _) =>
                {
                    var box = (ComboBox)view;
                    if (index / 10 % 2 == 0)
                    {
                        box.SetBinding(ComboBox.SelectedItemProperty, row);
                    }
                    else
                    {
                        box.SelectedIndex = 0;
                    }
                }),
        };
        var window = Show(list);

        for (int index = 0; index < rows.Length; index++)
        {
            list.ScrollIntoView(index);
            window.PerformLayout();
        }

        CollectionAssert.AreEqual(Enumerable.Repeat<object?>("c", rows.Length).ToArray(), rows.Select(row => row.Value).ToArray());
        window.Close();
    }

    [TestMethod]
    public void AnElementOutsideTheRow_WritesToItsSourceWhileARowIsFilled()
    {
        var source = new ObservableValue<string>("");
        var detail = new TextBox();
        detail.BindText(source);
        var list = new ListBox
        {
            Height = 100,
            ItemsSource = ItemsView.Create(["only"]),
            ItemTemplate = new DelegateTemplate<string>(
                build: _ => new Label(),
                bind: (_, item, _, _) => detail.Text = item),
        };

        var window = Show(new StackPanel().Children(detail, list));

        Assert.AreEqual("only", source.Value);
        source.Value = "later";
        Assert.AreEqual("later", detail.Text, "the binding ended");
        window.Close();
    }

    private sealed class Reading
    {
        public ObservableValue<double> Level { get; init; } = null!;
    }

    [TestMethod]
    [DataRow("value")]
    [DataRow("converted value")]
    [DataRow("path")]
    [DataRow("combined values")]
    [DataRow("element")]
    [DataRow("converted element")]
    [DataRow("template")]
    public void ASourceChangedWhileItsValueIsShown_IsShownAgain(string kind)
    {
        var source = new ObservableValue<double>(1);
        var owner = new ProgressBar { Maximum = 100 };
        owner.SetBinding(RangeBase.ValueProperty, source);
        var target = new Slider { Maximum = 100 };
        switch (kind)
        {
            case "value":
                target.SetBinding(RangeBase.ValueProperty, source);
                break;
            case "converted value":
                target.SetBinding(RangeBase.ValueProperty, source, static value => value, static value => value);
                break;
            case "path":
                target.SetBinding(RangeBase.ValueProperty, new Reading { Level = source }, BindingPath.From<Reading>().Then(static reading => reading.Level));
                break;
            case "combined values":
                target.SetBinding(RangeBase.ValueProperty, BindingInput.From(source), BindingInput.From(new ObservableValue<double>(0)), static (value, added) => value + added);
                break;
            case "element":
                target.SetBinding(RangeBase.ValueProperty, owner, RangeBase.ValueProperty);
                break;
            case "converted element":
                target.SetBinding(RangeBase.ValueProperty, owner, RangeBase.ValueProperty, static value => value, static value => value);
                break;
            default:
                owner.Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
                {
                    context.Bind(target, RangeBase.ValueProperty, RangeBase.ValueProperty, BindingMode.TwoWay);
                    return target;
                });
                break;
        }

        var follower = new Slider { Maximum = 100 };
        follower.SetBinding(RangeBase.ValueProperty, owner, RangeBase.ValueProperty, BindingMode.OneWay);
        var window = Show(owner);
        Assert.AreEqual(1.0, target.Value);

        target.ValueChanged += value => source.Value = value == 2 ? 5 : source.Value;
        source.Value = 2;

        Assert.AreEqual((5.0, 5.0, 5.0, 5.0), (source.Value, owner.Value, target.Value, follower.Value));
        window.Close();
    }

    [TestMethod]
    [DataRow("value")]
    [DataRow("converted value")]
    [DataRow("path")]
    [DataRow("element")]
    [DataRow("converted element")]
    public void AnAssignmentWhileTheSourceTakesAnEarlierValue_IsTheOneThatStays(string kind)
    {
        var target = new Slider { Maximum = 100 };
        var source = new ObservableValue<double>(1);
        var element = new Slider { Maximum = 100, Value = 1 };
        void Answer(double value)
        {
            if (value == 2)
            {
                target.Value = 5;
            }
        }

        switch (kind)
        {
            case "value":
                target.SetBinding(RangeBase.ValueProperty, source);
                break;
            case "converted value":
                target.SetBinding(RangeBase.ValueProperty, source, static value => value, static value => value);
                break;
            case "path":
                target.SetBinding(RangeBase.ValueProperty, new Reading { Level = source }, BindingPath.From<Reading>().Then(static reading => reading.Level));
                break;
            case "element":
                target.SetBinding(RangeBase.ValueProperty, element, RangeBase.ValueProperty);
                break;
            default:
                target.SetBinding(RangeBase.ValueProperty, element, RangeBase.ValueProperty, static value => value, static value => value);
                break;
        }

        source.Subscribe(() => Answer(source.Value));
        element.ValueChanged += Answer;

        target.Value = 2;

        double kept = kind.EndsWith("element") ? element.Value : source.Value;
        Assert.AreEqual((5.0, 5.0), (target.Value, kept));
    }
}
