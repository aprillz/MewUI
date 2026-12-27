namespace Aprillz.MewUI.Controls;

/// <summary>
/// Owns the drop-down menu for a single control: the cached <see cref="ContextMenu"/>, the model it
/// was built for, and the hand-off between the owner's IsDropDownOpen property and the menu's open
/// state. Shared by the drop-down button family, which differ in activation policy rather than in
/// menu lifecycle.
/// </summary>
internal sealed class DropDownMenuController
{
    private readonly Control _owner;
    private readonly Func<Menu?> _getMenu;
    private readonly Func<double> _getMaxHeight;
    private readonly Action _raiseOpening;
    private readonly Action _raiseClosed;
    private readonly Action<bool> _setIsOpen;

    private ContextMenu? _menuPopup;
    private Menu? _menuModel;
    private ContextMenu? _openMenu;
    private bool _isDisposed;
    private SystemBackdrop? _backdrop;

    public DropDownMenuController(
        Control owner,
        Func<Menu?> getMenu,
        Func<double> getMaxHeight,
        Action raiseOpening,
        Action raiseClosed,
        Action<bool> setIsOpen)
    {
        _owner = owner;
        _getMenu = getMenu;
        _getMaxHeight = getMaxHeight;
        _raiseOpening = raiseOpening;
        _raiseClosed = raiseClosed;
        _setIsOpen = setIsOpen;
    }

    /// <summary>
    /// True while this controller writes the owner's open state, so the owner's property callback
    /// does not hand the same change back.
    /// </summary>
    public bool IsSynchronizing { get; private set; }

    /// <summary>
    /// Follows the owner's open state becoming true. The opening handler runs first, because it may
    /// fill or swap the model; the owner goes back to false when that leaves nothing to show. A menu
    /// whose owner is not in a window yet opens once it is.
    /// </summary>
    public void Open()
    {
        if (_isDisposed || _openMenu != null)
        {
            return;
        }

        _raiseOpening();

        var model = _getMenu();
        if (model == null || model.Items.Count == 0)
        {
            SetIsOpen(false);
            return;
        }

        var popup = EnsurePopup(model);
        double maxHeight = _getMaxHeight();
        if (double.IsFinite(maxHeight) && maxHeight > 0)
        {
            popup.MaxMenuHeight = maxHeight;
        }

        _openMenu = popup;
        popup.SystemBackdrop = _backdrop;
        popup.Placement = MenuPlacement.Below;
        popup.PlacementTarget = _owner;
        popup.IsOpen = true;
    }

    /// <summary>Follows the owner's popup material, on the open menu as well.</summary>
    public void SetBackdrop(SystemBackdrop? backdrop)
    {
        _backdrop = backdrop;
        if (_openMenu != null)
        {
            _openMenu.SystemBackdrop = backdrop;
        }
    }

    /// <summary>Follows the owner's open state becoming false.</summary>
    public void Close()
    {
        var popup = _openMenu;
        if (_isDisposed || popup == null)
        {
            return;
        }

        popup.IsOpen = false;

        // A menu that was still waiting for a window reports no close of its own.
        if (ReferenceEquals(_openMenu, popup))
        {
            FinishClose();
        }
    }

    /// <summary>Drops the cached menu after the model changed, closing it when open.</summary>
    public void OnMenuChanged()
    {
        if (_isDisposed)
        {
            return;
        }

        CloseAndReport();
        DisposePopup();
    }

    public void NotifyThemeChanged(Theme oldTheme, Theme newTheme)
    {
        // A cached menu can exist while closed (Parent == null), so it gets no Window broadcast.
        if (_menuPopup is ContextMenu popup && popup.Parent == null)
        {
            FrameworkElement.NotifyThemeChangedDeep(popup, oldTheme, newTheme);
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        CloseAndReport();
        DisposePopup();
        _isDisposed = true;
    }

    private void CloseAndReport()
    {
        if (_openMenu != null)
        {
            Close();
            SetIsOpen(false);
        }
    }

    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // The model can have emptied between the owner's request and the window the menu waited for.
        if (ReferenceEquals(sender, _openMenu) && _openMenu!.Menu.Items.Count == 0)
        {
            e.Cancel = true;
            _openMenu = null;
            SetIsOpen(false);
        }
    }

    private void OnMenuClosed(object? sender, PopupClosedEventArgs e)
    {
        if (!_isDisposed && ReferenceEquals(sender, _openMenu))
        {
            FinishClose();
        }
    }

    private void FinishClose()
    {
        _openMenu = null;
        SetIsOpen(false);
        _raiseClosed();
    }

    private ContextMenu EnsurePopup(Menu model)
    {
        if (_menuPopup != null && ReferenceEquals(_menuModel, model))
        {
            return _menuPopup;
        }

        DisposePopup();
        _menuModel = model;
        _menuPopup = new ContextMenu(model);
        _menuPopup.Opening += OnMenuOpening;
        _menuPopup.Closed += OnMenuClosed;
        return _menuPopup;
    }

    private void DisposePopup()
    {
        if (_menuPopup != null)
        {
            _menuPopup.Opening -= OnMenuOpening;
            _menuPopup.Closed -= OnMenuClosed;
            _menuPopup.Dispose();
        }

        _menuPopup = null;
        _menuModel = null;
    }

    private void SetIsOpen(bool value)
    {
        IsSynchronizing = true;
        try
        {
            _setIsOpen(value);
        }
        finally
        {
            IsSynchronizing = false;
        }
    }
}
