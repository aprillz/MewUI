using System.ComponentModel;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// The open state of the controls that sit on a <see cref="Popup"/>: writing it opens and closes the
/// surface, a value set before a window waits for one, and a close the framework decides on is
/// written back without replacing a binding.
/// </summary>
[TestClass]
public sealed class PopupOpenStateTests
{
    [TestMethod]
    public void ContextMenu_IsOpenOpensOnThePlacementTargetAndClosedFiresOnce()
    {
        if (Skip()) return;

        var (window, target) = Host();
        var menu = CreateMenu();
        int opened = 0;
        int closed = 0;
        menu.Opened += (_, _) => opened++;
        menu.Closed += (_, _) => closed++;
        menu.Placement = MenuPlacement.Below;
        menu.PlacementTarget = target;

        menu.IsOpen = true;
        Assert.AreEqual(1, window.OpenPopupCount, "writing true did not open the menu");
        Assert.AreEqual(1, opened);
        Assert.AreSame(menu, window.FocusManager.FocusedElement, "the open menu did not take the keys");

        menu.IsOpen = false;
        menu.Close();
        Assert.AreEqual(0, window.OpenPopupCount);
        Assert.AreEqual(1, closed);
    }

    [TestMethod]
    public void ContextMenu_OpeningCancelKeepsItClosed()
    {
        if (Skip()) return;

        var (window, target) = Host();
        var menu = CreateMenu();
        menu.Opening += (_, e) => e.Cancel = true;

        menu.Show(target);

        Assert.IsFalse(menu.IsOpen, "a cancelled open left the value true");
        Assert.AreEqual(0, window.OpenPopupCount);
    }

    [TestMethod]
    public void ContextMenu_ShowSetsTheStateAndCloseClearsIt()
    {
        if (Skip()) return;

        var (window, target) = Host();
        var menu = CreateMenu();

        menu.Show(target, new Point(20, 20));
        Assert.IsTrue(menu.IsOpen);
        Assert.AreSame(target, menu.PlacementTarget);

        menu.Show(target, new Point(60, 60));
        Assert.AreEqual(1, window.OpenPopupCount, "showing an open menu again left two surfaces");
        Assert.IsTrue(menu.IsOpen);

        menu.Close();
        Assert.IsFalse(menu.IsOpen);
        Assert.AreEqual(0, window.OpenPopupCount);
        Assert.AreSame(target, menu.PlacementTarget, "the target was dropped when the menu closed");
    }

    [TestMethod]
    public void ContextMenu_ValueSetBeforeAWindowOpensOnceTheTargetIsInOne()
    {
        if (Skip()) return;

        var target = new Border { Width = 40, Height = 20 };
        var menu = CreateMenu();
        menu.Placement = MenuPlacement.Below;
        menu.PlacementTarget = target;

        menu.IsOpen = true;
        Assert.IsTrue(menu.IsOpen, "the value was dropped before the target reached a window");

        var window = HeadlessWindow.Create();
        window.Content = target;
        window.PerformLayout();

        Assert.AreEqual(1, window.OpenPopupCount, "the menu did not open once its target was in a window");
        menu.Close();
    }

    [TestMethod]
    public void ContextMenu_PolicyCloseWritesFalseThroughTheBinding()
    {
        if (Skip()) return;

        var (window, target) = Host();
        var menu = CreateMenu();
        menu.Placement = MenuPlacement.Below;
        menu.PlacementTarget = target;
        var source = new ObservableValue<bool>(false);
        menu.SetBinding(ContextMenu.IsOpenProperty, source);

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding did not open the menu");

        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));
        Assert.IsFalse(menu.IsOpen);
        Assert.IsFalse(source.Value, "the close did not reach the binding source");

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding was lost when the framework closed the menu");
        menu.Close();
    }

    [TestMethod]
    public void ContextMenu_TargetLeavingTheTreeClosesAndDoesNotReopen()
    {
        if (Skip()) return;

        var (window, target) = Host();
        var menu = CreateMenu();
        menu.Show(target, new Point(20, 20));

        window.Content = null;

        Assert.IsFalse(menu.IsOpen, "the menu outlived its target");

        window.Content = target;
        window.PerformLayout();
        Assert.AreEqual(0, window.OpenPopupCount, "the menu reopened when its target came back");
    }

    [TestMethod]
    public void ComboBox_ValueSetBeforeAWindowOpensOnceInOne()
    {
        if (Skip()) return;

        var combo = CreateComboBox();

        combo.IsDropDownOpen = true;
        Assert.IsTrue(combo.IsDropDownOpen, "the value was dropped before the control reached a window");

        var window = HeadlessWindow.Create();
        window.Content = combo;
        window.PerformLayout();

        Assert.AreEqual(1, window.OpenPopupCount, "the drop-down did not open once its control was in a window");
        combo.IsDropDownOpen = false;
        Assert.AreEqual(0, window.OpenPopupCount);
    }

    [TestMethod]
    public void ComboBox_PolicyCloseWritesFalseThroughTheBinding()
    {
        if (Skip()) return;

        var combo = CreateComboBox();
        var window = HeadlessWindow.Create();
        window.Content = combo;
        window.PerformLayout();
        var source = new ObservableValue<bool>(false);
        combo.SetBinding(PopupOwnerBase.IsDropDownOpenProperty, source, BindingMode.TwoWay);

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding did not open the drop-down");

        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));
        Assert.IsFalse(combo.IsDropDownOpen);
        Assert.IsFalse(source.Value, "the close did not reach the binding source");

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding was lost when the framework closed the drop-down");
        combo.IsDropDownOpen = false;
    }

    [TestMethod]
    public void ComboBox_CloseIsWrittenToTheBindingOnce()
    {
        if (Skip()) return;

        var (window, combo, _) = TemplatedComboBox();
        var model = new OpenModel();
        model.BindTo(combo);
        model.IsOpen = true;
        Assert.AreEqual(1, window.OpenPopupCount);
        model.Writes.Clear();

        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));

        Assert.AreEqual("False", string.Join(' ', model.Writes));
        Assert.AreEqual((0, false), (window.OpenPopupCount, combo.IsDropDownOpen));
    }

    [TestMethod]
    public void ComboBox_ASourceThatRefusesToCloseKeepsTheDropDownOpen()
    {
        if (Skip()) return;

        var (window, combo, popup) = TemplatedComboBox();
        var model = new OpenModel { RefusesToClose = true };
        model.BindTo(combo);
        model.IsOpen = true;

        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));

        Assert.AreEqual((1, true, true), (window.OpenPopupCount, combo.IsDropDownOpen, popup.IsOpen));

        model.RefusesToClose = false;
        model.IsOpen = false;
        Assert.AreEqual((0, false, false), (window.OpenPopupCount, combo.IsDropDownOpen, popup.IsOpen));
    }

    [TestMethod]
    public void ComboBox_CancelledOpeningWritesFalseThroughTheBinding()
    {
        if (Skip()) return;

        var (window, combo, popup) = TemplatedComboBox();
        popup.Opening += static (_, e) => e.Cancel = true;
        var model = new OpenModel();
        model.BindTo(combo);

        model.IsOpen = true;

        Assert.AreEqual(0, window.OpenPopupCount);
        Assert.AreEqual((false, false, false), (popup.IsOpen, combo.IsDropDownOpen, model.IsOpen));
    }

    [TestMethod]
    public void ComboBox_FollowsItsOwnerOnTheNextLayoutPass()
    {
        if (Skip()) return;

        var combo = CreateComboBox();
        combo.HorizontalAlignment = HorizontalAlignment.Left;
        combo.VerticalAlignment = VerticalAlignment.Top;
        combo.Width = 120;
        var window = HeadlessWindow.Create();
        window.Content = combo;
        window.PerformLayout();
        combo.IsDropDownOpen = true;
        var before = window.GetPopupBounds(window.OpenPopupAt(0));

        combo.Margin = new Thickness(50, 40, 0, 0);
        window.PerformLayout();

        var after = window.GetPopupBounds(window.OpenPopupAt(0));
        Assert.AreEqual(before.X + 50, after.X, "the drop-down did not follow its control");
        Assert.AreEqual(before.Y + 40, after.Y);
        combo.IsDropDownOpen = false;
    }

    [TestMethod]
    public void DropDownButton_PolicyCloseWritesFalseThroughTheBinding()
    {
        if (Skip()) return;

        var button = new DropDownButton { DropDownMenu = CreateModel() };
        var window = HeadlessWindow.Create();
        window.Content = button;
        window.PerformLayout();
        var source = new ObservableValue<bool>(false);
        button.SetBinding(DropDownButton.IsDropDownOpenProperty, source, BindingMode.TwoWay);

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding did not open the menu");

        window.RequestClosePopups(PopupCloseRequest.PointerDown(pointerLeaf: null));
        Assert.IsFalse(button.IsDropDownOpen);
        Assert.IsFalse(source.Value, "the close did not reach the binding source");

        source.Value = true;
        Assert.AreEqual(1, window.OpenPopupCount, "the binding was lost when the framework closed the menu");
        button.IsDropDownOpen = false;
    }

    private static bool Skip()
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        Assert.Inconclusive("The GDI backend is Windows-only.");
        return true;
    }

    private static (Window window, Border target) Host()
    {
        var window = HeadlessWindow.Create();
        var target = new Border { Focusable = true };
        window.Content = target;
        window.PerformLayout();
        return (window, target);
    }

    private static Menu CreateModel()
        => new Menu().Item(new Command("test.openstate.one", "One")).Item(new Command("test.openstate.two", "Two"));

    private static ContextMenu CreateMenu() => new(CreateModel());

    private static (Window Window, ComboBox Combo, Popup Popup) TemplatedComboBox()
    {
        var popup = new Popup();
        var combo = CreateComboBox();
        combo.Template = new DelegateControlTemplate<ComboBox>((_, context) =>
        {
            context.Register(PopupOwnerBase.PART_POPUP, popup);
            return new Border { Child = popup };
        });
        var window = HeadlessWindow.Create();
        window.Content = combo;
        window.PerformLayout();
        return (window, combo, popup);
    }

    private sealed class OpenModel : INotifyPropertyChanged
    {
        private bool _isOpen;

        public event PropertyChangedEventHandler? PropertyChanged;

        public List<bool> Writes { get; } = [];

        public bool RefusesToClose { get; set; }

        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                Writes.Add(value);
                if (_isOpen != value && (value || !RefusesToClose))
                {
                    _isOpen = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOpen)));
                }
            }
        }

        public void BindTo(ComboBox combo)
            => combo.SetBinding(
                PopupOwnerBase.IsDropDownOpenProperty,
                this,
                static model => model.IsOpen,
                static (model, value) => model.IsOpen = value,
                mode: BindingMode.TwoWay);
    }

    private static ComboBox CreateComboBox()
    {
        var combo = new ComboBox();
        combo.Items("one", "two", "three");
        return combo;
    }
}
