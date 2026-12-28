using System.ComponentModel;

namespace Aprillz.MewUI.Controls;

public sealed partial class ToolBar
{
    /// <summary>
    /// The popup an overflow button opens. It holds the entry controls the band could not fit, borrowed from the
    /// toolbar for as long as it is open rather than rebuilt as menu rows, so an entry keeps its toggle
    /// state, its bindings and the handlers the application attached. Anything the band can show can be
    /// shown here, including entries with no command behind them.
    /// </summary>
    internal sealed class OverflowPopup
    {
        private sealed class PopupParts
        {
            internal readonly Popup Popup = new();
            internal readonly ToolBarGroupPlate Frame = new() { IsHitTestVisible = true, IsOverflowFrame = true };
            internal readonly WrapPanel Panel = new();
            internal readonly List<Element> Borrowed = new();
            internal readonly List<Separator> Separators = new();
            internal int SeparatorsUsed;
        }

        private PopupParts? _parts;
        private ToolBar? _owner;
        private ToolBarOverflowButton? _anchor;
        private Action? _fill;
        private bool _isShown;
        private bool _detaching;

        private PopupParts CreateParts()
        {
            var parts = new PopupParts();
            parts.Panel.Orientation = Orientation.Horizontal;
            parts.Panel.Spacing = ENTRY_SPACING;
            parts.Frame.Content = parts.Panel;
            parts.Frame.Padding = new Thickness(GROUP_PADDING);
            parts.Popup.Content = parts.Frame;
            parts.Popup.PlacementTarget = _anchor;
            parts.Popup.Opening += OnOpening;
            parts.Popup.Opened += (_, _) => SetShown(true);
            parts.Popup.Closed += (_, _) =>
            {
                ReturnBorrowed();
                SetShown(false);
            };
            return parts;
        }

        /// <summary>Whether the popup is on screen.</summary>
        internal bool IsOpen => _isShown;

        /// <summary>
        /// Raised when the popup comes on screen or leaves it, and with false when a request to open finds nothing
        /// to show. Not raised while the popup is closed for visuals that are being built again.
        /// </summary>
        internal event Action<bool>? OpenChanged;

        /// <summary>Raised once the borrowed controls belong to the toolbar again.</summary>
        internal event Action? Returned;

        /// <summary>Ties the popup to the button it opens from, and to what fills it each time it opens.</summary>
        internal void Attach(ToolBar owner, ToolBarOverflowButton anchor, Action fill)
        {
            _owner = owner;
            _anchor = anchor;
            _fill = fill;
            if (_parts != null)
            {
                _parts.Popup.PlacementTarget = anchor;
            }
        }

        /// <summary>Opens the popup; a request made before the button is in a window opens after its next layout pass.</summary>
        internal void Open() => (_parts ??= CreateParts()).Popup.IsOpen = true;

        internal void Close() => _parts?.Popup.Close();

        /// <summary>Closes the popup for visuals that are being built again, which open it anew from the model.</summary>
        internal void Detach()
        {
            _detaching = true;
            try
            {
                Close();
            }
            finally
            {
                _detaching = false;
            }
        }

        /// <summary>Takes an entry control from the toolbar for as long as the popup is open.</summary>
        internal void Add(Element control)
        {
            var parts = _parts!;
            parts.Borrowed.Add(control);
            parts.Panel.Add(control);
        }

        internal void AddSeparator()
        {
            var parts = _parts!;
            if (parts.SeparatorsUsed == parts.Separators.Count)
            {
                parts.Separators.Add(new Separator());
            }

            parts.Panel.Add(parts.Separators[parts.SeparatorsUsed++]);
        }

        /// <summary>What the popup is showing, entries and rules in the order they were added.</summary>
        internal IReadOnlyList<Element> Items => _parts?.Panel.Children ?? [];

        internal void SyncBackdrop()
        {
            if (_parts != null)
            {
                _parts.Popup.SystemBackdrop = _owner?.PopupSystemBackdrop;
            }
        }

        private void OnOpening(object? sender, CancelEventArgs args)
        {
            // Anything the previous opening borrowed goes back first.
            ReturnBorrowed();
            var owner = _owner;
            if (owner == null || _fill == null)
            {
                args.Cancel = true;
                return;
            }

            // The plate style leaves a group's plate without a border; the popup frame draws one in its colour.
            var theme = owner.Theme;
            var parts = _parts!;
            parts.Frame.BorderThickness = theme.Metrics.ControlBorderThickness;

            // The band is one row, so the popup wraps rather than running off the window. Six entries is
            // what a group holds before it reads as a row of its own.
            parts.Frame.MaxWidth = (theme.Metrics.BaseControlHeight * 6) + (GROUP_PADDING * 2);

            _fill();
            if (parts.Borrowed.Count == 0)
            {
                // Nothing is cut, so there is nothing to open: the request goes back to false.
                args.Cancel = true;
                Returned?.Invoke();
                OpenChanged?.Invoke(false);
                return;
            }

            // One overflow at a time, however the second one was asked for.
            var shown = owner._shownOverflow;
            if (shown != null && !ReferenceEquals(shown, this))
            {
                shown.Close();
            }

            owner._shownOverflow = this;
            SyncBackdrop();
        }

        private void SetShown(bool shown)
        {
            _isShown = shown;
            if (!shown && _owner != null && ReferenceEquals(_owner._shownOverflow, this))
            {
                _owner._shownOverflow = null;
            }

            if (_anchor != null)
            {
                _anchor.IsOverflowOpen = shown;
            }

            if (!_detaching)
            {
                OpenChanged?.Invoke(shown);
            }
        }

        private void ReturnBorrowed()
        {
            var parts = _parts!;
            bool hadAny = parts.Borrowed.Count > 0;

            foreach (var control in parts.Borrowed)
            {
                parts.Panel.Remove(control);
                control.Parent = _owner?.PartsParent;
            }

            parts.Borrowed.Clear();

            for (int index = 0; index < parts.SeparatorsUsed; index++)
            {
                parts.Panel.Remove(parts.Separators[index]);
            }

            parts.SeparatorsUsed = 0;

            if (hadAny)
            {
                Returned?.Invoke();
            }
        }
    }

    private static ToolBarOverflowButton CreateOverflowButton(Action opening)
    {
        var overflowButton = new ToolBarOverflowButton
        {
            Padding = new Thickness(0),
            MinWidth = OVERFLOW_BUTTON_WIDTH,
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Stretch,
            Focusable = false,
            IsTabStop = false,
            Content = new GlyphElement { Kind = GlyphKind.ChevronDown, GlyphSize = 3 },
        };
        overflowButton.Click += opening;
        return overflowButton;
    }

    /// <summary>Opens or closes the overflow of the group the model names, once the visuals are current.</summary>
    internal void OnOverflowRequested(ToolBarGroup group)
    {
        // Visuals that are about to be built again read the model when they are built.
        if (!_visualsValid)
        {
            return;
        }

        foreach (var band in _visuals)
        {
            foreach (var visual in band.Groups)
            {
                if (ReferenceEquals(visual.Group, group))
                {
                    visual.SyncOverflow();
                    return;
                }
            }
        }
    }

    /// <inheritdoc cref="OnOverflowRequested(ToolBarGroup)"/>
    internal void OnOverflowRequested(ToolBarBand band)
    {
        if (!_visualsValid)
        {
            return;
        }

        foreach (var visual in _visuals)
        {
            if (ReferenceEquals(visual.Band, band))
            {
                visual.SyncOverflow();
                return;
            }
        }
    }
}
