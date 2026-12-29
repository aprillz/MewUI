using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// The kind of answer a message box button gives, which sets its place among the buttons and the dialog result.
/// </summary>
public enum MessageButtonRole
{
    /// <summary>The affirmative answer, such as OK or Yes; the result is true.</summary>
    Accept,
    /// <summary>
    /// The way out, such as Cancel; the result is null beside a <see cref="Destructive"/> button and false otherwise.
    /// </summary>
    Reject,
    /// <summary>The negative answer, such as No or Don't Save; the result is false.</summary>
    Destructive
}

public sealed record MessageButton(string Text, MessageButtonRole Role);

public sealed class MessageBoxOptions
{
    public string Message { get; set; } = string.Empty;
    public string? Title { get; set; }
    public PromptIconKind Icon { get; set; } = PromptIconKind.Info;
    public IReadOnlyList<MessageButton>? Buttons { get; set; }
    public string? Detail { get; set; }
    public Window? Owner { get; set; }
    public List<MessageBoxCheckBox>? CheckBoxes { get; set; }
}

public sealed class MessageBoxCheckBox
{
    public string Text { get; set; } = string.Empty;
    public bool IsChecked { get; set; }

    public MessageBoxCheckBox(string text, bool initialChecked = false)
    {
        Text = text;
        IsChecked = initialChecked;
    }
}

public sealed class MessageBoxWindow : Window
{
    private readonly PromptIconKind _icon;
    private readonly string _message;
    private readonly string? _detail;
    private readonly IReadOnlyList<MessageButton> _buttons;
    private readonly List<MessageBoxCheckBox> _checkBoxes;

    private readonly List<(MessageBoxCheckBox proxy, CheckBox control)> _checkBoxControls = [];
    private bool _pendingRecenter;
    // Client size captured before the detail pane toggles, so the resize can grow around the center.
    private Size _sizeBeforeDetailToggle;

    /// <summary>
    /// Gets the result of the chosen button's role; closing without a choice gives null beside a
    /// <see cref="MessageButtonRole.Destructive"/> button, otherwise the result of the reject button, or true without one.
    /// </summary>
    public bool? DialogResult { get; private set; }

    internal static IReadOnlyList<MessageButton> ButtonsOk =>
        [new(MewUIStrings.CommonOK.Value, MessageButtonRole.Accept)];

    internal static IReadOnlyList<MessageButton> ButtonsOkCancel =>
        [new(MewUIStrings.CommonOK.Value, MessageButtonRole.Accept), new(MewUIStrings.CommonCancel.Value, MessageButtonRole.Reject)];

    internal static IReadOnlyList<MessageButton> ButtonsYesNo =>
        [new(MewUIStrings.CommonYes.Value, MessageButtonRole.Accept), new(MewUIStrings.CommonNo.Value, MessageButtonRole.Destructive)];

    internal static IReadOnlyList<MessageButton> ButtonsYesNoCancel =>
        [new(MewUIStrings.CommonYes.Value, MessageButtonRole.Accept), new(MewUIStrings.CommonNo.Value, MessageButtonRole.Destructive), new(MewUIStrings.CommonCancel.Value, MessageButtonRole.Reject)];

    public MessageBoxWindow(
        string message,
        PromptIconKind icon = PromptIconKind.Info,
        IReadOnlyList<MessageButton>? buttons = null,
        string? detail = null,
        List<MessageBoxCheckBox>? checkBoxes = null,
        string? title = null)
    {
        _message = message;
        _icon = icon;
        _buttons = buttons ?? ButtonsOk;
        _detail = detail;
        _checkBoxes = checkBoxes ?? [];

        Title = title ?? IconToTitle(icon);
        Padding = new Thickness(16);
        StartupLocation = WindowStartupLocation.CenterOwner;
        IsAlertWindow = true;
        ShowInTaskbar = false;

        Closed += OnDialogClosed;
        PreviewKeyDown += OnPreviewKeyDown;
        BuildContent();
    }

    public void SetMaxHeightFromOwner(Window? owner)
    {
        double maxHeight = owner != null && owner.RenderSize.Height > 0
            ? owner.RenderSize.Height * 0.8
            : 600;
        WindowSize = WindowSize.FitContentSize(800, maxHeight);
    }

    /// <summary>
    /// Keeps the window's center fixed across a resize, clamped to the work area it sits on.
    /// </summary>
    private void KeepCenterAfterResize(Size sizeBefore, Size sizeAfter)
    {
        if (Handle == 0 || sizeBefore.Width <= 0 || sizeBefore.Height <= 0)
        {
            return;
        }

        var position = Position;
        double left = position.X - ((sizeAfter.Width - sizeBefore.Width) / 2);
        double top = position.Y - ((sizeAfter.Height - sizeBefore.Height) / 2);

        // Re-centering on the owner would drag a window the user moved back to the owner's monitor,
        // and crossing monitors mid-resize restarts the fit at a different scale.
        double scale = DpiScale <= 0 ? 1.0 : DpiScale;
        var centerPx = new Point(
            (left + (sizeAfter.Width / 2)) * scale,
            (top + (sizeAfter.Height / 2)) * scale);
        var workAreaPx = Application.Current.PlatformHost.GetWorkAreaForPoint(centerPx);
        if (workAreaPx.Width > 0 && workAreaPx.Height > 0)
        {
            double minLeft = workAreaPx.X / scale;
            double minTop = workAreaPx.Y / scale;
            double maxLeft = (workAreaPx.Right / scale) - sizeAfter.Width;
            double maxTop = (workAreaPx.Bottom / scale) - sizeAfter.Height;
            left = Math.Clamp(left, minLeft, Math.Max(minLeft, maxLeft));
            top = Math.Clamp(top, minTop, Math.Max(minTop, maxTop));
        }

        Position = new Point(left, top);
    }

    private void BuildContent()
    {
        bool hasDetail = !string.IsNullOrEmpty(_detail);

        // Buttons - ordered by platform convention
        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        AddButtons(buttonPanel);

        // Body
        var bodyPanel = new StackPanel
        {
            MinWidth = 160,
            Orientation = Orientation.Vertical,
            Spacing = 12
        };

        bodyPanel.Add(new TextBlock
        {
            Text = _message,
            TextWrapping = TextWrapping.Wrap,
        });

        // Detail toggle
        if (hasDetail)
        {
            var detailTextBox = new MultiLineTextBox
            {
                Text = _detail!,
                IsReadOnly = true,
                Wrap = true,
                IsVisible = false,
                SizeToDocument = true,
            };

            var detailAt = new AccessText();
            detailAt.RawText = MewUIStrings.PromptShowDetail.Value;
            var detailCheckBox = new CheckBox
            {
                Content = detailAt,
                Margin = new Thickness(0, 12, 0, 0)
            };
            detailCheckBox.CheckedChanged += isChecked =>
            {
                _sizeBeforeDetailToggle = ClientSize;
                detailTextBox.IsVisible = isChecked == true;
                _pendingRecenter = true;
            };

            bodyPanel.Add(detailCheckBox);
            bodyPanel.Add(detailTextBox);

            ClientSizeChanged += newSize =>
            {
                if (_pendingRecenter)
                {
                    _pendingRecenter = false;
                    KeepCenterAfterResize(_sizeBeforeDetailToggle, newSize);
                }
            };
        }

        var checkBoxPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 6
        };

        foreach (var proxy in _checkBoxes)
        {
            var at = new AccessText();
            at.RawText = proxy.Text;
            var cb = new CheckBox
            {
                Content = at,
                IsChecked = proxy.IsChecked
            };
            _checkBoxControls.Add((proxy, cb));
            checkBoxPanel.Add(cb);
        }

        checkBoxPanel.IsVisible = checkBoxPanel.Children.Count > 0;

        // Layout
        var iconControl = new PromptIcon
        {
            Kind = _icon,
            Width = 48,
            Height = 48,
            VerticalAlignment = VerticalAlignment.Top
        };
        DockPanel.SetDock(iconControl, Dock.Left);
        DockPanel.SetDock(checkBoxPanel, Dock.Bottom);
        DockPanel.SetDock(buttonPanel, Dock.Bottom);

        var root = new DockPanel
        {
            Spacing = 16
        };
        root.Add(buttonPanel);
        root.Add(checkBoxPanel);
        root.Add(iconControl);
        root.Add(bodyPanel);

        RecordTemplatedParent(root, this);
        Content = root;
    }

    private void AddButtons(StackPanel panel)
    {
        // Sort by platform convention. Standard order places the primary action first.
        // Standard: Accept, Destructive, Reject (left to right)
        // Reversed: Reject, Destructive, Accept (primary on the trailing side)
        var ordered = PlatformConventions.Current.ReverseButtonOrder
            ? _buttons.OrderBy(b => b.Role switch
            {
                MessageButtonRole.Reject => 0,
                MessageButtonRole.Destructive => 1,
                MessageButtonRole.Accept => 2,
                _ => 1,
            })
            : _buttons.OrderBy(b => b.Role switch
            {
                MessageButtonRole.Accept => 0,
                MessageButtonRole.Destructive => 1,
                MessageButtonRole.Reject => 2,
                _ => 1,
            });

        foreach (var button in ordered)
        {
            var result = RoleToResult(button.Role);
            var btn = new Button
            {
                MinWidth = 60,
                Content = new Label
                {
                    Text = button.Text,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.Click += () => CloseWith(result);
            panel.Add(btn);
        }
    }

    private static string IconToTitle(PromptIconKind icon) => icon switch
    {
        PromptIconKind.Info => MewUIStrings.PromptInformation.Value,
        PromptIconKind.Warning => MewUIStrings.PromptWarning.Value,
        PromptIconKind.Error => MewUIStrings.PromptError.Value,
        PromptIconKind.Question => MewUIStrings.PromptQuestion.Value,
        PromptIconKind.Success => MewUIStrings.PromptSuccess.Value,
        PromptIconKind.Shield => MewUIStrings.PromptShield.Value,
        PromptIconKind.Crash => MewUIStrings.PromptCrash.Value,
        _ => string.Empty,
    };

    private bool? RoleToResult(MessageButtonRole role) => role switch
    {
        MessageButtonRole.Accept => true,
        // False already means the destructive answer when both are offered, so backing out needs a value of its own.
        MessageButtonRole.Reject => HasDestructiveButton ? null : false,
        _ => false,
    };

    private bool HasDestructiveButton => _buttons.Any(b => b.Role == MessageButtonRole.Destructive);

    private void CloseWith(bool? result)
    {
        DialogResult = result;
        foreach (var (proxy, control) in _checkBoxControls)
        {
            proxy.IsChecked = control.IsChecked == true;
        }

        Close();
    }

    private void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnDialogClosed()
    {
        // If closed without clicking a button (X button, Escape, etc.), treat as Reject.
        if (DialogResult == null && !HasDestructiveButton)
        {
            // If a reject button exists, use false; otherwise true (OK-only dialog).
            DialogResult = _buttons.Any(b => b.Role == MessageButtonRole.Reject) ? false : true;
        }
    }
}
