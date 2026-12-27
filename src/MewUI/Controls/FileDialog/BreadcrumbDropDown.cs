using System.Numerics;
using Aprillz.MewUI.Animation;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// A breadcrumb separator chevron that opens a list of the folder's subdirectories. It reuses the popup
/// lifecycle from <see cref="PopupOwnerBase"/> and its template shows only a bare chevron (no ComboBox
/// chrome), so it keeps the plain glyph footprint. The chevron rotates from "&gt;" to "v" as the popup opens.
/// </summary>
internal sealed class BreadcrumbDropDown : PopupOwnerBase
{
    // Removes beforefieldinit: nothing reads the field below, so trimming would otherwise drop its
    // initializer and the registration with it.
    static BreadcrumbDropDown() { }

    // Hover and open feedback matching the adjacent flat crumb buttons, so the chevron reads as clickable.
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<BreadcrumbDropDown>(static () => new Style(typeof(BreadcrumbDropDown))
        {
            Transitions = [Transition.Create(BackgroundProperty)],
            Setters =
            [
                // The hover hue at zero alpha: Color.Transparent is white and would flash as the fill ramps in.
                Setter.Create(BackgroundProperty, theme => theme.Palette.ButtonHoverBackground.WithAlpha(0)),
                Setter.Create(BorderThicknessProperty, 0.0),
                Setter.Create(CornerRadiusProperty, theme => theme.Metrics.ControlCornerRadius),
                Setter.Create(TemplateProperty, (ControlTemplate?)new DelegateControlTemplate<BreadcrumbDropDown>(BuildTemplate)),
                Setter.ForTarget(DropDownBase.NAME_CHEVRON, TextElement.ForegroundProperty, theme => theme.Palette.DisabledText),
            ],
            Triggers =
            [
                new StateTrigger
                {
                    Match = VisualStateFlags.Hot,
                    Setters = [Setter.Create(BackgroundProperty, theme => theme.Palette.ButtonHoverBackground.WithAlpha(128))],
                },
                new StateTrigger
                {
                    Match = VisualStateFlags.Active,
                    Setters = [Setter.Create(BackgroundProperty, theme => theme.Palette.ButtonHoverBackground.WithAlpha(128))],
                },
            ],
        });

    private const double GLYPH_SIZE = 4;
    private const double ANIM_MS = 140;
    private const string NAME_ROTATION = "ChevronRotation";

    private readonly string _folderPath;
    private readonly Func<string, IReadOnlyList<string>> _listSubdirs;
    private readonly Action<string> _navigate;

    private IReadOnlyList<string> _subdirs = [];
    private AnimationClock? _clock;
    private double _progress;        // 0 closed .. 1 open (chevron rotation)
    private double _fromProgress;
    private double _toProgress;
    private TransformDecorator? _rotation;

    public BreadcrumbDropDown(string folderPath, Func<string, IReadOnlyList<string>> listSubdirs, Action<string> navigate)
    {
        _folderPath = folderPath;
        _listSubdirs = listSubdirs;
        _navigate = navigate;

        // Bare glyph: no chrome and no tab stop. It remains focusable so clicking the owner while its
        // popup is open does not clear focus, close the popup, and then reopen it with the same press.
        // Same padding as the crumb buttons so chevron and crumbs read as consistent clickable segments.
        Padding = new Thickness(4);
        Focusable = true;
        IsTabStop = false;
        // Fill the crumb row height so the hover background is a comfortable target; width stays the glyph
        // footprint, so horizontal spacing is unchanged.
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    private static Element BuildTemplate(BreadcrumbDropDown owner, ControlTemplateContext ctx)
    {
        var chevron = new GlyphElement { Kind = GlyphKind.ChevronRight, GlyphSize = GLYPH_SIZE };
        ctx.Register(DropDownBase.NAME_CHEVRON, chevron);

        // '>' rotates toward 'v' about its centre as the popup opens.
        var rotation = new TransformDecorator { Child = chevron }.Center();
        ctx.Register(NAME_ROTATION, rotation);

        var popupHost = new Border();
        ctx.Register(PART_POPUP_HOST, popupHost);
        var popup = new Popup { Content = popupHost };
        ctx.Register(PART_POPUP, popup);

        // The padding around the glyph footprint sizes the clickable and hover segment.
        var chrome = new Border { Child = new Grid().Children(rotation, popup) };
        ctx.BindChrome(chrome);
        ctx.Bind(chrome, PaddingProperty);
        return chrome;
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _rotation = GetTemplateChild<TransformDecorator>(NAME_ROTATION);
        UpdateRotation();
    }

    protected override void OnTemplateDetached()
    {
        _rotation = null;
        base.OnTemplateDetached();
    }

    protected override bool PopupSizesToContent => true;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // Only open when the folder has subfolders; an empty folder leaves the chevron inert.
        if (e.Button == MouseButton.Left && !IsDropDownOpen)
        {
            _subdirs = _listSubdirs(_folderPath);
            if (_subdirs.Count == 0)
            {
                return;
            }
        }

        base.OnMouseDown(e);
    }

    protected override void OnIsDropDownOpenChanged(bool oldValue, bool newValue)
    {
        base.OnIsDropDownOpenChanged(oldValue, newValue);
        AnimateTo(newValue ? 1.0 : 0.0);
    }

    protected override UIElement CreatePopupContent()
    {
        var list = new ListBox().Items(_subdirs.ToArray()).ZebraStriping(false);
        list.SelectionChanged += OnPopupSelectionChanged;
        return list;
    }

    protected override void SyncPopupContent(UIElement popup)
    {
        // Cheap and idempotent (called again per-frame while bounds are dirty): just clear a stale pick.
        if (popup is ListBox list && list.SelectedIndex >= 0)
        {
            list.SelectedIndex = -1;
        }
    }

    private void OnPopupSelectionChanged(object? item)
    {
        if (item is string name && name.Length > 0)
        {
            CommitTargetValue(IsDropDownOpenProperty, false);
            _navigate(Path.Combine(_folderPath, name));
        }
    }

    private void AnimateTo(double target)
    {
        _fromProgress = _progress;
        _toProgress = target;
        _clock ??= new AnimationClock(TimeSpan.FromMilliseconds(ANIM_MS), Easing.Default)
            .AttachTo(this);
        _clock.TickCallback = OnAnimationTick;
        _clock.Stop();
        _clock.Start();
    }

    private void OnAnimationTick(double easedProgress)
    {
        _progress = _fromProgress + (_toProgress - _fromProgress) * easedProgress;
        UpdateRotation();
    }

    private void UpdateRotation()
    {
        if (_rotation != null)
        {
            _rotation.Transform = Matrix3x2.CreateRotation((float)(_progress * (Math.PI / 2)));
        }
    }

    protected override void OnDispose()
    {
        _clock?.Stop();
        _clock = null;
        base.OnDispose();
    }
}
