namespace Aprillz.MewUI.Controls;

/// <summary>
/// A button whose activation opens a drop-down menu. It has no primary command: every activation
/// path opens the menu, and the menu items carry the commands.
/// </summary>
[TemplatePart(PART_DROP_DOWN_BUTTON, typeof(Button), IsRequired = true)]
public sealed partial class DropDownButton : ContentControl
{
    /// <summary>Name of the required template part that carries the button face and opens the menu.</summary>
    public const string PART_DROP_DOWN_BUTTON = "PART_DropDownButton";

    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<DropDownButton>(DefaultStyles.CreateDropDownButtonStyle);

    public static readonly MewProperty<Menu?> DropDownMenuProperty =
        MewProperty<Menu?>.Register<DropDownButton>(nameof(DropDownMenu), null,
            MewPropertyOptions.None,
            static (self, _, _) => self._menu.OnMenuChanged());

    public static readonly MewProperty<bool> IsDropDownOpenProperty =
        MewProperty<bool>.Register<DropDownButton>(nameof(IsDropDownOpen), false,
            MewPropertyOptions.AffectsRender | MewPropertyOptions.AffectsVisualState,
            static (self, _, newValue) => self.OnIsDropDownOpenChanged(newValue));

    public static readonly MewProperty<double> MaxDropDownHeightProperty =
        MewProperty<double>.Register<DropDownButton>(nameof(MaxDropDownHeight), double.PositiveInfinity);

    public static readonly MewProperty<SystemBackdrop?> PopupSystemBackdropProperty =
        MewProperty<SystemBackdrop?>.Register<DropDownButton>(nameof(PopupSystemBackdrop), null, MewPropertyOptions.None,
            static (self, _, newValue) => self._menu.SetBackdrop(newValue));

    private readonly DropDownMenuController _menu;
    private Button? _facePart;

    static DropDownButton()
    {
        FocusableProperty.OverrideDefaultValue<DropDownButton>(true);
    }

    public DropDownButton()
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

    /// <summary>Gets or sets the menu the drop-down opens.</summary>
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

        _facePart = GetRequiredTemplateChild<Button>(PART_DROP_DOWN_BUTTON);
        _facePart.Click += OnFaceClick;
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();

        if (_facePart != null)
        {
            _facePart.Click -= OnFaceClick;
            _facePart = null;
        }
    }

    private void OnFaceClick()
    {
        // The part is not focusable, so activation keeps the keyboard on the owner.
        Focus();
        ToggleDropDown();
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

    internal override void OnAccessKey()
    {
        Focus();
        ToggleDropDown();
    }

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
        base.OnKeyDown(e);

        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        if (e.Key is Key.Space or Key.Enter or Key.F4 || (e.Key == Key.Down && e.AltKey))
        {
            ToggleDropDown();
            e.Handled = true;
        }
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
