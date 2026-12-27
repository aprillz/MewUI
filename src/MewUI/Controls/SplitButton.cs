namespace Aprillz.MewUI.Controls;

/// <summary>
/// A button split into a primary face that runs <see cref="CommandSourceControl.Command"/> and a
/// drop-down face that opens a menu. When the command cannot execute, only the primary face goes
/// inactive; the menu stays reachable.
/// </summary>
[TemplatePart(PART_PRIMARY_BUTTON, typeof(Button), IsRequired = true)]
[TemplatePart(PART_DROP_DOWN_BUTTON, typeof(Button), IsRequired = true)]
public sealed partial class SplitButton : Button
{
    /// <summary>Name of the required template part that runs the primary action.</summary>
    public const string PART_PRIMARY_BUTTON = "PART_PrimaryButton";

    /// <summary>Name of the required template part that opens the menu.</summary>
    public const string PART_DROP_DOWN_BUTTON = "PART_DropDownButton";

    /// <summary>Name the default template registers the line between the two faces with, for style setters.</summary>
    public const string NAME_SEPARATOR = "Separator";

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<SplitButton>(DefaultStyles.CreateSplitButtonStyle);

    public static readonly MewProperty<Menu?> DropDownMenuProperty =
        MewProperty<Menu?>.Register<SplitButton>(nameof(DropDownMenu), null,
            MewPropertyOptions.None,
            static (self, _, _) => self._menu.OnMenuChanged());

    public static readonly MewProperty<bool> IsDropDownOpenProperty =
        MewProperty<bool>.Register<SplitButton>(nameof(IsDropDownOpen), false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState,
            static (self, _, newValue) => self.OnIsDropDownOpenChanged(newValue));

    public static readonly MewProperty<double> MaxDropDownHeightProperty =
        MewProperty<double>.Register<SplitButton>(nameof(MaxDropDownHeight), double.PositiveInfinity);

    public static readonly MewProperty<SystemBackdrop?> PopupSystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<SplitButton>(nameof(PopupSystemBackdrop), null, MewPropertyOptions.None,
            static (self, _, newValue) => self._menu.SetBackdrop(newValue));

    private static readonly MewPropertyKey<bool> IsPrimaryEnabledPropertyKey =
        MewProperty<bool>.RegisterReadOnly<SplitButton>(nameof(IsPrimaryEnabled), true);

    /// <summary>Identifies the <see cref="IsPrimaryEnabled"/> property.</summary>
    public static readonly MewProperty<bool> IsPrimaryEnabledProperty = IsPrimaryEnabledPropertyKey.Property;

    private readonly DropDownMenuController _menu;
    private Button? _primaryPart;
    private Button? _dropDownPart;

    // Removes beforefieldinit so the registration above runs on first instantiation rather than on
    // first static field access, which instantiating alone does not guarantee.
    static SplitButton() { }

    public SplitButton()
    {
        _menu = new DropDownMenuController(
            this,
            () => DropDownMenu,
            () => MaxDropDownHeight,
            () => DropDownOpening?.Invoke(),
            () => DropDownClosed?.Invoke(),
            value => CommitTargetValue(IsDropDownOpenProperty, value));
    }

    /// <summary>
    /// Gets or sets the material behind the drop-down menu; null follows the popup this control is in, and then the
    /// window's <see cref="Window.PopupSystemBackdrop"/>.
    /// </summary>
    public SystemBackdrop? PopupSystemBackdrop
    {
        get => GetValue(PopupSystemBackdropProperty);
        set => SetValue(PopupSystemBackdropProperty, value);
    }

    /// <summary>
    /// Gets whether the primary action can run: false while the command cannot execute. A template binds the enabled
    /// state of the primary part to it.
    /// </summary>
    public bool IsPrimaryEnabled => GetValue(IsPrimaryEnabledProperty);

    /// <summary>Gets or sets the menu the drop-down face opens.</summary>
    public Menu? DropDownMenu
    {
        get => GetValue(DropDownMenuProperty);
        set => SetValue(DropDownMenuProperty, value);
    }

    /// <summary>Gets or sets whether the menu is open.</summary>
    public bool IsDropDownOpen
    {
        get => GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    /// <summary>
    /// Gets or sets an upper bound on the menu height; the default is no bound.
    /// </summary>
    /// <remarks>
    /// The menu is never taller than the room on the side it opens toward, and scrolls beyond
    /// either limit.
    /// </remarks>
    public double MaxDropDownHeight
    {
        get => GetValue(MaxDropDownHeightProperty);
        set => SetValue(MaxDropDownHeightProperty, value);
    }

    /// <summary>Occurs right before the menu opens, so items can be rebuilt.</summary>
    public event Action? DropDownOpening;

    /// <summary>Occurs after the menu closed.</summary>
    public event Action? DropDownClosed;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _primaryPart = GetRequiredTemplateChild<Button>(PART_PRIMARY_BUTTON);
        _dropDownPart = GetRequiredTemplateChild<Button>(PART_DROP_DOWN_BUTTON);

        _primaryPart.Click += OnPrimaryPartClick;
        _dropDownPart.Click += OnDropDownPartClick;
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();

        if (_primaryPart != null)
        {
            _primaryPart.Click -= OnPrimaryPartClick;
            _primaryPart = null;
        }

        if (_dropDownPart != null)
        {
            _dropDownPart.Click -= OnDropDownPartClick;
            _dropDownPart = null;
        }
    }

    private void OnPrimaryPartClick()
    {
        // The parts are not focusable, so activation keeps the keyboard on the owner. The part does
        // not carry the command; the owner runs it once through the activation gate below.
        Focus();
        OnClick();
    }

    private void OnDropDownPartClick()
    {
        Focus();
        ToggleDropDown();
    }

    /// <summary>
    /// The single activation gate. Pointer forwarding, Space, Enter, the access key and
    /// <see cref="Button.RaiseClick"/> all arrive here, so a command that cannot execute runs from
    /// no path at all.
    /// </summary>
    protected override void OnClick()
    {
        if (!IsPrimaryEnabled)
        {
            return;
        }

        base.OnClick();
    }

    protected override bool ComputeIsEnabledSuggestion()
    {
        // Button promotes CanExecute to the whole control; a split button keeps the drop-down
        // reachable and reports the same answer for the primary face only.
        SetValue(IsPrimaryEnabledPropertyKey, QueryCommandCanExecute());
        return true;
    }

    private void OnIsDropDownOpenChanged(bool newValue)
    {
        if (_menu.IsSynchronizing)
        {
            return;
        }

        if (newValue)
        {
            _menu.Open();
        }
        else
        {
            _menu.Close();
        }
    }

    private void ToggleDropDown() => CommitTargetValue(IsDropDownOpenProperty, !IsDropDownOpen);

    protected override VisualState ComputeVisualState()
    {
        var state = base.ComputeVisualState();
        if (IsDropDownOpen)
        {
            return state with { Flags = state.Flags | VisualStateFlags.Active };
        }

        return state;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && IsEffectivelyEnabled && (e.Key == Key.F4 || (e.Key == Key.Down && e.AltKey)))
        {
            ToggleDropDown();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnThemeChanged(Theme oldTheme, Theme newTheme)
    {
        base.OnThemeChanged(oldTheme, newTheme);
        _menu.NotifyThemeChanged(oldTheme, newTheme);
    }

    protected override void OnDispose()
    {
        _menu.Dispose();
        base.OnDispose();
    }
}
