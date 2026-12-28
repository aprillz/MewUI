using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Diagnostics;
using Aprillz.MewUI.Text;
using Aprillz.MewUI.Resources;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Shared text layout and rendering base for text elements. Carries alignment, wrapping and trimming,
/// owns the font and formatted-text layout, and renders <see cref="DisplayText"/>. Subclasses decide what
/// the displayed string is: <see cref="TextBlock"/> exposes it as <see cref="TextBlock.Text"/>, while
/// <see cref="AccessText"/> derives it from raw mnemonic markup.
/// </summary>
public abstract partial class TextBlockBase : TextElement, IDisposable
{
    public static readonly MewProperty<TextAlignment> TextAlignmentProperty =
        MewProperty<TextAlignment>.Register<TextBlockBase>(nameof(TextAlignment), TextAlignment.Left,
            MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<TextAlignment> VerticalTextAlignmentProperty =
        MewProperty<TextAlignment>.Register<TextBlockBase>(nameof(VerticalTextAlignment), TextAlignment.Center,
            MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<TextWrapping> TextWrappingProperty =
        MewProperty<TextWrapping>.Register<TextBlockBase>(nameof(TextWrapping), TextWrapping.NoWrap,
            MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnTextWrappingChanged());

    public static readonly MewProperty<TextTrimming> TextTrimmingProperty =
        MewProperty<TextTrimming>.Register<TextBlockBase>(nameof(TextTrimming), TextTrimming.None,
            MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.OnTextTrimmingChanged());

    public static readonly MewProperty<double> LineSpacingProperty =
        MewProperty<double>.Register<TextBlockBase>(nameof(LineSpacing), 0.0,
            MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.InvalidateTextLayout());

    public static readonly MewProperty<LineBoxTrim> LineBoxTrimProperty =
        MewProperty<LineBoxTrim>.Register<TextBlockBase>(nameof(LineBoxTrim), LineBoxTrim.None,
            MewPropertyOptions.AffectsLayout,
            static (self, _, _) => self.InvalidateTextLayout());

    private readonly List<TextPaintSpan> _paintSpans = [];
    private readonly List<GeometryStyleRun> _geometryRuns = [];

    // Measure asks without the arranged box and render asks with it, so each keeps its own layout;
    // one shared slot would be built again for each whenever the element is measured.
    private readonly LayoutSlot _measureLayout = new();
    private readonly LayoutSlot _renderLayout = new();

    // The width measure wrapped against; render keeps those line breaks at whatever width it is arranged.
    private double _measuredWrapWidth = double.NaN;
    private long _textRevision;
    private long _breaksRevision = -1;
    private bool _hasExplicitLineBreaks;

    /// <summary>
    /// The string actually measured and rendered. Subclasses map their own content onto it.
    /// </summary>
    protected abstract string DisplayText { get; }

    /// <summary>
    /// Gets or sets the horizontal text alignment.
    /// </summary>
    public TextAlignment TextAlignment
    {
        get => GetValue(TextAlignmentProperty);
        set => SetValue(TextAlignmentProperty, value);
    }

    /// <summary>
    /// Gets or sets the vertical text alignment.
    /// </summary>
    public TextAlignment VerticalTextAlignment
    {
        get => GetValue(VerticalTextAlignmentProperty);
        set => SetValue(VerticalTextAlignmentProperty, value);
    }

    /// <summary>
    /// Gets or sets the text wrapping mode.
    /// </summary>
    public TextWrapping TextWrapping
    {
        get => GetValue(TextWrappingProperty);
        set => SetValue(TextWrappingProperty, value);
    }

    /// <summary>
    /// Gets or sets the text trimming mode.
    /// </summary>
    public TextTrimming TextTrimming
    {
        get => GetValue(TextTrimmingProperty);
        set => SetValue(TextTrimmingProperty, value);
    }

    /// <summary>
    /// Gets or sets the extra gap between lines (in DIPs); 0 keeps the natural leading and
    /// negative values tighten.
    /// </summary>
    public double LineSpacing
    {
        get => GetValue(LineSpacingProperty);
        set => SetValue(LineSpacingProperty, value);
    }

    /// <summary>
    /// Gets or sets cap-height trimming of the outer line boxes; ink may paint outside the
    /// trimmed bounds.
    /// </summary>
    public LineBoxTrim LineBoxTrim
    {
        get => GetValue(LineBoxTrimProperty);
        set => SetValue(LineBoxTrimProperty, value);
    }

    private void OnTextWrappingChanged() => InvalidateTextLayout();
    private void OnTextTrimmingChanged() => InvalidateTextLayout();

    protected void InvalidateTextLayout()
    {
        _measureLayout.Layout = null;
        _renderLayout.Layout = null;
        _textRevision++;
    }

    // Rendering resolves wrapping every frame, so the scan is kept until the text revision moves.
    private bool HasExplicitLineBreaks
    {
        get
        {
            if (_breaksRevision != _textRevision)
            {
                _hasExplicitLineBreaks = DisplayText.AsSpan().IndexOfAny('\r', '\n') >= 0;
                _breaksRevision = _textRevision;
            }
            return _hasExplicitLineBreaks;
        }
    }

    protected override void OnMewPropertyChanged(MewProperty property)
    {
        base.OnMewPropertyChanged(property);

        // Everything the layout request carries: the font style, and the alignment the engine
        // resolves per line. VerticalTextAlignment only moves the draw origin.
        if (property.Id == TextElement.FontFamilyProperty.Id ||
            property.Id == TextElement.FontSizeProperty.Id ||
            property.Id == TextElement.FontWeightProperty.Id ||
            property.Id == TextElement.LineHeightProperty.Id ||
            property.Id == TextElement.LetterSpacingProperty.Id ||
            property.Id == TextAlignmentProperty.Id)
        {
            InvalidateTextLayout();
        }
    }

    /// <summary>Explicit line breaks need line assembly, which only the wrapping paths run.</summary>
    private TextWrapping ResolveWrapping()
        => TextWrapping == TextWrapping.NoWrap && HasExplicitLineBreaks ? TextWrapping.Wrap : TextWrapping;

    private ITextLayout GetOrCreateTextLayout(LayoutSlot slot, TextWrapping wrapping, double maxWidth, double maxHeight)
    {
        // Render runs every frame; rebuilding the request would copy the text and rebuild a cache
        // key each time, so the resolved layout is held until an input actually changes. The inputs
        // are compared rather than trusted to invalidation because inherited font values change
        // without notifying this element.
        // Built here rather than through Control's helper: a text block is a TextElement, not a Control.
        var style = new TextRunStyle(FontFamily, FontSize, FontWeight, FontStyle == FontStyle.Italic);
        uint dpi = GetDpi();
        double? lineHeight = ResolvedLineHeight;
        double letterSpacing = LetterSpacing;
        int fontVersion = FontRegistry.Version;
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        var paragraph = slot.Paragraph;
        bool sameMetrics = paragraph != null &&
            paragraph.MaxWidth.Equals(maxWidth) &&
            paragraph.MaxHeight.Equals(maxHeight) &&
            paragraph.Wrapping == wrapping &&
            paragraph.LineHeight.Equals(lineHeight) &&
            paragraph.LetterSpacing.Equals(letterSpacing) &&
            paragraph.Culture.Name == culture.Name;
        if (slot.Layout != null && sameMetrics && slot.Dpi == dpi && slot.FontVersion == fontVersion && slot.Style == style)
        {
            return slot.Layout;
        }

        if (!sameMetrics || paragraph == null ||
            paragraph.Trimming != TextTrimming ||
            paragraph.Alignment != TextAlignment ||
            !paragraph.LineSpacing.Equals(LineSpacing) ||
            paragraph.LineBoxTrim != LineBoxTrim)
        {
            paragraph = new TextParagraphStyle
            {
                MaxWidth = maxWidth,
                MaxHeight = maxHeight,
                Wrapping = wrapping,
                Trimming = TextTrimming,
                Alignment = TextAlignment,
                LineHeight = lineHeight,
                LetterSpacing = letterSpacing,
                LineSpacing = LineSpacing,
                LineBoxTrim = LineBoxTrim,
                Culture = culture
            };
        }

        _geometryRuns.Clear();
        OnGetTextGeometryRuns(style, _geometryRuns);
        var engine = GetGraphicsFactory().TextEngine;
        string text = DisplayText;
        if (engine is ManagedTextEngine managed && _geometryRuns.Count == 0 &&
            text.Length <= TextLayoutLimits.SHARED_TEXT_LENGTH)
        {
            slot.Layout = managed.GetOrCreateLabel(text, dpi, style, paragraph);
        }
        else
        {
            // Independent owners keep the measured layout alive when render asks for a different box.
            slot.Layout = engine.GetOrCreateLayout(
                new TextLayoutRequest
                {
                    Text = text.AsMemory(),
                    Dpi = dpi,
                    DefaultStyle = style,
                    Runs = _geometryRuns.Count == 0 ? [] : _geometryRuns.ToArray(),
                    Paragraph = paragraph,
                    Revision = _textRevision
                },
                TextLayoutCachePolicy.Owner,
                ReferenceEquals(slot, _renderLayout) ? this : slot);
        }
        slot.Paragraph = paragraph;
        slot.Dpi = dpi;
        slot.FontVersion = fontVersion;
        slot.Style = style;
        return slot.Layout;
    }

    protected override Size MeasureContent(Size availableSize)
    {
        if (string.IsNullOrEmpty(DisplayText))
        {
            return Size.Empty;
        }

        var wrapping = ResolveWrapping();
        double maxWidth = double.PositiveInfinity;
        if (wrapping != TextWrapping.NoWrap)
        {
            maxWidth = availableSize.Width;
            if (double.IsNaN(maxWidth) || maxWidth <= 0 || double.IsPositiveInfinity(maxWidth))
            {
                maxWidth = 1_000_000;
            }
        }

        // Measuring against an unbounded height keeps trimming out of the desired size; it applies
        // at render time, where the arranged bounds are known.
        var measured = GetOrCreateTextLayout(_measureLayout, wrapping, maxWidth, double.PositiveInfinity).MeasuredSize;
        double wrapWidth = wrapping == TextWrapping.NoWrap ? double.NaN : maxWidth;
        if (!wrapWidth.Equals(_measuredWrapWidth))
        {
            _measuredWrapWidth = wrapWidth;

            // The drawn lines follow this width, and a new one can break them differently in a box of the same size.
            InvalidateVisual();
        }

        // The desired width ceils to a device pixel, and wrapped text buys one more. Arrange snaps
        // the left and right edges independently and can land the box a device pixel under the
        // measured width, which would clip the last pixel of the widest line. Text that cannot wrap
        // is clipped by design, so it takes no slack and keeps measuring like the single-line
        // inputs it sits next to.
        double dpiScale = GetDpi() / 96.0;
        double width = Math.Ceiling(measured.Width * dpiScale) / dpiScale;
        if (wrapping != TextWrapping.NoWrap)
        {
            width += 1 / dpiScale;
        }

        return new Size(width, measured.Height);
    }

    /// <summary>
    /// Line count and height of the layout the render pass would use for the arranged bounds. The
    /// measure pass answers for an unbounded height, so only this reports the wrapping the user
    /// actually sees.
    /// </summary>
    internal (int LineCount, double ContentHeight) GetRenderLayoutMetrics()
    {
        if (string.IsNullOrEmpty(DisplayText))
        {
            return (0, 0);
        }

        var layout = GetRenderLayout(Bounds, out _);
        return (layout.Lines.Count, layout.ContentHeight);
    }

    /// <summary>Returns the layout drawn in <paramref name="bounds"/>, with the offset that aligns its lines in them.</summary>
    private ITextLayout GetRenderLayout(Rect bounds, out double alignmentOffset)
    {
        var wrapping = ResolveWrapping();
        alignmentOffset = 0;
        if (wrapping == TextWrapping.NoWrap)
        {
            // Aligning leaves out the whitespace a line ends with, whose width only the engine knows.
            if (TextAlignment == TextAlignment.Left || !char.IsWhiteSpace(DisplayText[^1]))
            {
                // One unbroken line that is not cut lays out the same at any box size and only moves inside the box, so
                // the layout measure made is the one drawn and text that changes is laid out once, not twice.
                var line = GetOrCreateTextLayout(_measureLayout, wrapping, double.PositiveInfinity, double.PositiveInfinity);
                double lineWidth = line.Lines[0].Bounds.Width;
                if (TextTrimming == TextTrimming.None || lineWidth <= bounds.Width)
                {
                    double room = Math.Max(0, bounds.Width - lineWidth);
                    alignmentOffset = TextAlignment switch
                    {
                        TextAlignment.Center => -room * 0.5,
                        TextAlignment.Right => -room,
                        _ => 0,
                    };
                    return line;
                }
            }

            return GetOrCreateTextLayout(_renderLayout, wrapping, bounds.Width, bounds.Height);
        }

        if (!double.IsFinite(_measuredWrapWidth))
        {
            return GetOrCreateTextLayout(_renderLayout, wrapping, bounds.Width, bounds.Height);
        }

        // As in WPF, lines break where measure broke them; a box a pixel narrower would push a word onto a line with no room.
        // The height only decides which lines trimming drops, so without that the layout measure made is the one drawn.
        var layout = GetOrCreateTextLayout(_measureLayout, wrapping, _measuredWrapWidth, double.PositiveInfinity);
        if (TextTrimming != TextTrimming.None && layout.ContentHeight > bounds.Height)
        {
            layout = GetOrCreateTextLayout(_renderLayout, wrapping, _measuredWrapWidth, bounds.Height);
        }

        double spare = _measuredWrapWidth - bounds.Width;
        alignmentOffset = TextAlignment switch
        {
            TextAlignment.Center => spare / 2,
            TextAlignment.Right => spare,
            _ => 0,
        };
        return layout;
    }

    protected override void OnRender(IGraphicsContext context)
    {
        if (string.IsNullOrEmpty(DisplayText))
        {
            return;
        }

        var bounds = Bounds;
        ITextLayout layout;
        double alignmentOffset;
        using (DevToolsGate.IsSupported ? ProfilerMarkers.TextLayout.Auto() : default)
        {
            layout = GetRenderLayout(bounds, out alignmentOffset);
        }

        double y = VerticalTextAlignment switch
        {
            TextAlignment.Center => bounds.Y + Math.Max(0, (bounds.Height - layout.ContentHeight) * 0.5),
            TextAlignment.Bottom => bounds.Y + Math.Max(0, bounds.Height - layout.ContentHeight),
            _ => bounds.Y
        };

        // Recomputed per frame rather than cached with the layout: the access-key underline appears
        // and disappears with the Alt state while the layout itself is unchanged.
        _paintSpans.Clear();
        OnGetTextPaintSpans(_paintSpans);
        var spans = _paintSpans.Count == 0
            ? ReadOnlyMemory<TextPaintSpan>.Empty
            : _paintSpans.ToArray();

        using (DevToolsGate.IsSupported ? ProfilerMarkers.TextDraw.Auto() : default)
        {
            var options = new TextDrawOptions(Foreground, spans, Owner: this);
            var origin = new Point(bounds.X - alignmentOffset, y);
            // The engine draws from an origin with no extent of its own, so text longer than the
            // arranged box would paint over whatever sits next to it.
            if (layout.MeasuredSize.Width > bounds.Width + 0.5 || layout.ContentHeight > bounds.Height + 0.5)
            {
                context.Save();
                try
                {
                    context.SetClip(LayoutRounding.MakeClipRect(bounds, GetDpi() / 96.0));
                    context.Text.Draw(layout, origin, in options);
                }
                finally
                {
                    context.Restore();
                }
            }
            else
            {
                context.Text.Draw(layout, origin, in options);
            }
        }
    }

    /// <summary>
    /// Contributes paint spans applied to the rendered text, such as the access-key underline.
    /// Offsets index <see cref="DisplayText"/>.
    /// </summary>
    protected virtual void OnGetTextPaintSpans(IList<TextPaintSpan> output)
    {
    }

    /// <summary>
    /// Contributes per-range font overrides. Ranges index <see cref="DisplayText"/>, must not
    /// overlap, and <paramref name="defaultStyle"/> is the style unstyled text uses.
    /// </summary>
    protected virtual void OnGetTextGeometryRuns(in TextRunStyle defaultStyle, IList<GeometryStyleRun> output)
    {
    }

    protected override void OnDpiChanged(uint oldDpi, uint newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateTextLayout();
    }

    protected override void OnDispose()
    {
        base.OnDispose();
        _measureLayout.Layout = null;
        _renderLayout.Layout = null;
    }

    /// <summary>A layout and the inputs it was built for.</summary>
    private sealed class LayoutSlot
    {
        public ITextLayout? Layout;
        public TextParagraphStyle? Paragraph;
        public TextRunStyle Style;
        public uint Dpi;
        public int FontVersion;
    }

    internal string DisplayTextInternal => DisplayText;
}
