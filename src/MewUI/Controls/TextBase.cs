using System.Diagnostics;
using System.Globalization;

using Aprillz.MewUI.Input;
using Aprillz.MewUI.Platform;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;
using Aprillz.MewUI.Text.Editing;

namespace Aprillz.MewUI.Controls;

/// <summary>
/// Base class for text input controls built on the managed text engine.
/// </summary>
// Rebuilt hierarchy (agent/textBase/plan.md). Text-surface exposure is deferred to leaves:
// the base owns document/session/IME/clipboard machinery but no public Text/SelectedText.
[TemplatePart(PART_CONTENT_HOST, typeof(Border), IsRequired = true)]
[TemplatePart(PART_PLACEHOLDER, typeof(UIElement))]
public abstract partial class TextBase : Control, ITextCompositionClient, ITextCompositionEditor, ITextInputClient
{
    private static readonly bool _defaultStyleRegistered =
        DefaultStyles.Register<TextBase>(DefaultStyles.CreateTextBaseStyle);

    public static readonly MewProperty<ImeMode> ImeModeProperty =
        MewProperty<ImeMode>.Register<TextBase>(nameof(ImeMode), ImeMode.Auto);

    private static readonly MewPropertyKey<int> SelectionStartPropertyKey =
        MewProperty<int>.RegisterReadOnly<TextBase>(nameof(SelectionStart), 0);

    public static readonly MewProperty<int> SelectionStartProperty = SelectionStartPropertyKey.Property;

    private static readonly MewPropertyKey<int> SelectionLengthPropertyKey =
        MewProperty<int>.RegisterReadOnly<TextBase>(nameof(SelectionLength), 0);

    public static readonly MewProperty<int> SelectionLengthProperty = SelectionLengthPropertyKey.Property;

    /// <summary>The caret position as a character index into the document; a value past the text is its end.</summary>
    public static readonly MewProperty<int> CaretPositionProperty =
        MewProperty<int>.Register<TextBase>(nameof(CaretPosition), 0, MewPropertyOptions.None,
            static (self, _, newValue) => self.OnCaretPositionChanged(newValue),
            static (self, value) => Math.Clamp(value, 0, self._document.TextLength));

    // Published once an edit, undo or redo is complete; the CLR getters read the live history.
    private static readonly MewPropertyKey<bool> CanUndoPropertyKey =
        MewProperty<bool>.RegisterReadOnly<TextBase>(nameof(CanUndo), false);

    /// <summary>Whether an edit can be undone.</summary>
    public static readonly MewProperty<bool> CanUndoProperty = CanUndoPropertyKey.Property;

    private static readonly MewPropertyKey<bool> CanRedoPropertyKey =
        MewProperty<bool>.RegisterReadOnly<TextBase>(nameof(CanRedo), false);

    /// <summary>Whether an undone edit can be redone.</summary>
    public static readonly MewProperty<bool> CanRedoProperty = CanRedoPropertyKey.Property;

    public static readonly MewProperty<string> PlaceholderProperty =
        MewProperty<string>.Register<TextBase>(nameof(Placeholder), string.Empty,
            MewPropertyOptions.AffectsLayout | MewPropertyOptions.AffectsRender,
            static (self, _, _) => self.UpdatePlaceholderVisibility());

    private static readonly MewPropertyKey<bool> IsPlaceholderVisiblePropertyKey =
        MewProperty<bool>.RegisterReadOnly<TextBase>(nameof(IsPlaceholderVisible), false);

    /// <summary>Identifies the <see cref="IsPlaceholderVisible"/> property.</summary>
    public static readonly MewProperty<bool> IsPlaceholderVisibleProperty = IsPlaceholderVisiblePropertyKey.Property;

    /// <summary>
    /// The host part of a template: a <see cref="Border"/> the control puts its text into. The text is drawn and edited
    /// by the control itself, so a template without this part cannot show it. The control insets the text by its own
    /// <see cref="Control.Padding"/> inside the host, so a template does not bind that padding on the host.
    /// </summary>
    public const string PART_CONTENT_HOST = "PART_ContentHost";

    /// <summary>
    /// The optional placeholder of a template, which the template shows by binding its visibility to
    /// <see cref="IsPlaceholderVisible"/>. Without it the control draws <see cref="Placeholder"/> itself.
    /// </summary>
    public const string PART_PLACEHOLDER = "PART_Placeholder";

    private TextContentArea? _textArea;

    internal override Element? TemplateLayoutArea => _textArea;
    private Border? _contentHost;
    private UIElement? _placeholderPart;

    /// <summary>The element the text is drawn in under a template; null without one.</summary>
    private protected TextContentArea? TextArea => _textArea;

    /// <summary>Whether a template supplies the placeholder, so the control does not draw it.</summary>
    private protected bool HasPlaceholderPart => _placeholderPart != null;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _contentHost = GetRequiredTemplateChild<Border>(PART_CONTENT_HOST);
        _textArea = new TextContentArea((ITextContentAreaOwner)this);
        MoveTextChildrenTo(_textArea);
        _contentHost.Child = _textArea;
        _placeholderPart = GetTemplateChild<UIElement>(PART_PLACEHOLDER);
    }

    protected override void OnTemplateDetached()
    {
        base.OnTemplateDetached();
        if (_contentHost == null || _textArea == null)
        {
            return;
        }

        MoveTextChildrenTo(null);
        if (ReferenceEquals(_contentHost.Child, _textArea))
        {
            _contentHost.Child = null;
        }

        _textArea = null;
        _contentHost = null;
        _placeholderPart = null;
        MoveTextChildrenTo(this);
        InvalidateMeasure();
    }

    /// <summary>Moves the control's child visuals, such as scroll bars, to <paramref name="parent"/>.</summary>
    private protected virtual void MoveTextChildrenTo(Element? parent) { }

    private void UpdatePlaceholderVisibility()
        => SetValue(IsPlaceholderVisiblePropertyKey, _document.TextLength == 0 && !string.IsNullOrEmpty(Placeholder));

    /// <summary>The control's border box, or the content host's area under a template, in which the text sits.</summary>
    private protected Rect GetTextFrame()
    {
        if (_textArea != null)
        {
            return _textArea.Bounds;
        }

        return GetSnappedBorderBounds(Bounds).Deflate(new Thickness(GetBorderVisualInset()));
    }

    public override void InvalidateVisual()
    {
        base.InvalidateVisual();
        _textArea?.InvalidateVisual();
    }

    public static readonly MewProperty<bool> IsReadOnlyProperty =
        MewProperty<bool>.Register<TextBase>(nameof(IsReadOnly), false,
            MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<Color?> SelectionForegroundProperty =
        MewProperty<Color?>.Register<TextBase>(nameof(SelectionForeground), null,
            MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<Color> SelectionBackgroundProperty =
        MewProperty<Color>.Register<TextBase>(nameof(SelectionBackground), default,
            MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<Color?> PlaceholderForegroundProperty =
        MewProperty<Color?>.Register<TextBase>(nameof(PlaceholderForeground), null,
            MewPropertyOptions.AffectsRender);

    public static readonly MewProperty<Color?> CaretBrushProperty =
        MewProperty<Color?>.Register<TextBase>(nameof(CaretBrush), null,
            MewPropertyOptions.AffectsRender, static (self, _, _) => self.InvalidateCaret());

    public static readonly MewProperty<bool> AcceptTabProperty =
        MewProperty<bool>.Register<TextBase>(nameof(AcceptTab), false);

    public static readonly MewProperty<int> MaxLengthProperty =
        MewProperty<int>.Register<TextBase>(nameof(MaxLength), 0);

    // The invalidation hangs off the value rather than the blink tick, so no path can change the
    // phase without repainting the caret. AffectsRender is deliberately absent: it would discard
    // the whole visual where only the caret changed.
    private static readonly MewPropertyKey<bool> CaretVisiblePropertyKey =
        MewProperty<bool>.RegisterReadOnly<TextBase>(nameof(CaretVisible), true,
            changed: static (self, _, _) => self.InvalidateCaret());

    public static readonly MewProperty<bool> CaretVisibleProperty = CaretVisiblePropertyKey.Property;

    // Shared editing state: derived controls access the document/session directly, matching
    // the field names they used before the extraction. Reassigned only by ReplaceDocumentCore.
    private protected EditableTextDocument _document;
    private protected TextEditorSession _editor;
    private protected int _compositionStart;
    private protected int _compositionLength;
    private protected CompositionAttr[]? _compositionAttributes;
    private protected bool _syncingText;
    private string _textSnapshot = string.Empty;
    private long _textSnapshotVersion = -1;
    private static readonly TimeSpan _caretBlinkInterval = TimeSpan.FromMilliseconds(500);
    private DispatcherTimer? _caretTimer;
    private long _caretResetTimestamp;

    static TextBase()
    {
        FocusableProperty.OverrideDefaultValue<TextBase>(true);
    }

    protected TextBase()
        : this(new EditableTextDocument())
    {
    }

    protected TextBase(EditableTextDocument document)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _editor = new TextEditorSession(_document);
        Cursor = CursorType.IBeam;
        _document.Changed += OnDocumentTextChanged;
        _document.UndoAvailabilityChanged += SyncUndoMirrors;
        _editor.StateChanged += SyncSelectionMirrors;
        SyncUndoMirrors();
        BindStandardEditCommands();

        if (_document.TextLength > 0 && TextSyncProperty is MewProperty<string> mirror)
        {
            _syncingText = true;
            try
            {
                SetValue(mirror, GetTextSnapshot());
            }
            finally
            {
                _syncingText = false;
            }
        }
    }

    /// <summary>
    /// The control-declared property mirroring the document text (Text, Password, ...).
    /// The base never exposes a Text property itself; document changes are committed to this
    /// mirror so controls decide the name and shape of their text surface.
    /// </summary>
    private protected virtual MewProperty<string>? TextSyncProperty => null;

    /// <summary>Gets the selection start as a character index.</summary>
    public int SelectionStart => GetValue(SelectionStartProperty);
    /// <summary>Gets the selection length in UTF-16 code units.</summary>
    public int SelectionLength => GetValue(SelectionLengthProperty);

    /// <summary>
    /// Whether the caret is in the visible half of its blink. A layer drawing the caret in place of
    /// the built-in one reads this instead of keeping a second clock. Carries no render option: the
    /// blink invalidates the caret alone, and a whole-visual invalidation would undo that.
    /// </summary>
    public bool CaretVisible => GetValue(CaretVisibleProperty);

    /// <summary>
    /// Gets or sets the color the selected glyphs are painted in; null keeps their own colors, so a
    /// colorized document stays readable through a selection.
    /// </summary>
    public Color? SelectionForeground
    {
        get => GetValue(SelectionForegroundProperty);
        set => SetValue(SelectionForegroundProperty, value);
    }

    /// <summary>
    /// Gets or sets the color painted behind the selected text; the default style dims it while the
    /// control does not have focus.
    /// </summary>
    public Color SelectionBackground
    {
        get => GetValue(SelectionBackgroundProperty);
        set => SetValue(SelectionBackgroundProperty, value);
    }

    /// <summary>Occurs when the text changes.</summary>
    public event Action<string>? TextChanged;

    /// <summary>
    /// Gets or sets the IME mode for this text control.
    /// </summary>
    public ImeMode ImeMode
    {
        get => GetValue(ImeModeProperty);
        set => SetValue(ImeModeProperty, value);
    }

    /// <summary>
    /// Gets or sets the color of the placeholder text; null uses the theme's.
    /// </summary>
    public Color? PlaceholderForeground
    {
        get => GetValue(PlaceholderForegroundProperty);
        set => SetValue(PlaceholderForegroundProperty, value);
    }

    /// <summary>
    /// Gets or sets the color of the caret; null uses the text color.
    /// </summary>
    public Color? CaretBrush
    {
        get => GetValue(CaretBrushProperty);
        set => SetValue(CaretBrushProperty, value);
    }

    private protected Color EffectivePlaceholderForeground => PlaceholderForeground ?? Theme.Palette.PlaceholderText;

    /// <summary>
    /// Gets or sets the placeholder text shown while the document is empty.
    /// </summary>
    public string Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value ?? string.Empty);
    }

    /// <summary>Gets whether the text is empty and there is a <see cref="Placeholder"/> to show in its place.</summary>
    public bool IsPlaceholderVisible => GetValue(IsPlaceholderVisibleProperty);

    /// <summary>
    /// Gets or sets whether the text is read-only.
    /// </summary>
    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>
    /// Gets or sets whether Tab inserts a tab character instead of moving focus.
    /// </summary>
    public bool AcceptTab
    {
        get => GetValue(AcceptTabProperty);
        set => SetValue(AcceptTabProperty, value);
    }

    /// <summary>
    /// Gets or sets the maximum text length in UTF-16 code units. 0 means unlimited.
    /// </summary>
    public int MaxLength
    {
        get => GetValue(MaxLengthProperty);
        set => SetValue(MaxLengthProperty, Math.Max(0, value));
    }

    /// <summary>
    /// Gets or sets the caret position as a character index into the document.
    /// </summary>
    public int CaretPosition
    {
        get => _editor.CaretPosition;
        set
        {
            SetValue(CaretPositionProperty, Math.Clamp(value, 0, _document.TextLength));

            // Also the position the caret already has clears the selection and scrolls to the caret.
            MoveCaret(GetValue(CaretPositionProperty), extendSelection: false);
        }
    }

    private void OnCaretPositionChanged(int position)
    {
        // An observer of the property can have moved the caret again before this change got here.
        if (_editor.CaretPosition != position && GetValue(CaretPositionProperty) == position)
        {
            MoveCaret(position, extendSelection: false);
        }
    }

    /// <summary>Occurs when the control receives text input.</summary>
    public event Action<TextInputEventArgs>? TextInput;
    /// <summary>Occurs when an IME composition starts.</summary>
    public event Action<TextCompositionEventArgs>? TextCompositionStart;
    /// <summary>Occurs when the IME composition text changes.</summary>
    public event Action<TextCompositionEventArgs>? TextCompositionUpdate;
    /// <summary>Occurs when an IME composition ends.</summary>
    public event Action<TextCompositionEventArgs>? TextCompositionEnd;

    /// <summary>Gets or sets an optional clipboard override for hosted editors and tests.</summary>
    [FluentExcluded("Service injection")]
    public IClipboardService? ClipboardService { get; set; }

    /// <summary>
    /// Returns the raw selected document text. SelectedText is deliberately not exposed on the
    /// base: only controls whose text is public (TextBox, MultiLineTextBox) surface it.
    /// </summary>
    private protected string GetSelectedDocumentText() => _editor.Selection.Length == 0
        ? string.Empty
        : _document.GetText(_editor.Selection.Start, _editor.Selection.Length);

    /// <summary>Gets whether an edit can be undone.</summary>
    public bool CanUndo => _editor.CanUndo;
    /// <summary>Gets whether an undone edit can be redone.</summary>
    public bool CanRedo => _editor.CanRedo;

    private void BindStandardEditCommands()
    {
        // One shared handler set for keyboard defaults, menus and toolbars. Semantic edit gestures
        // are resolved by InputMap; direct key handling is limited to caret/navigation mechanics.
        Commands.Register(StandardCommands.Copy, this,
            static textBase => textBase.Copy(),
            static textBase => textBase.SupportsClipboardCopy && textBase._editor.Selection.Length > 0);
        Commands.Register(StandardCommands.Cut, this,
            static textBase => textBase.Cut(),
            static textBase => !textBase.IsReadOnly && textBase.SupportsClipboardCopy && textBase._editor.Selection.Length > 0);
        Commands.Register(StandardCommands.Paste, this,
            static (textBase, context) => textBase.PasteAsync(context.CancellationToken),
            static (textBase, _) => !textBase.IsReadOnly && textBase.ClipboardHasText());
        Commands.Register(StandardCommands.SelectAll, this,
            static textBase => textBase.SelectAllByUser(),
            static textBase => textBase._document.TextLength > 0);
        Commands.Register(StandardCommands.Undo, this,
            static textBase => textBase.Undo(),
            static textBase => !textBase.IsReadOnly && textBase.CanUndo);
        Commands.Register(StandardCommands.Redo, this,
            static textBase => textBase.Redo(),
            static textBase => !textBase.IsReadOnly && textBase.CanRedo);
    }

    public void Select(int start, int length)
    {
        _editor.SetSelection(start, length);
        ExcludeSelectionFromGesture();
    }

    /// <summary>
    /// Moves the caret, keeping the selection anchor where it is when extending. Extending is what
    /// a shifted arrow key does, and it is the only way to build a selection whose caret sits at its
    /// start: <see cref="Select"/> always leaves the caret at the end.
    /// </summary>
    public void MoveCaret(int position, bool extendSelection)
    {
        _editor.SetCaret(position, extendSelection);
        EnsureCaretVisible();
    }

    public void SelectAll()
    {
        _editor.SelectAll();
        ExcludeSelectionFromGesture();
    }

    /// <summary>Scrolls the view so the caret is visible.</summary>
    public void ScrollToCaret() => EnsureCaretVisible();

    /// <summary>
    /// Appends text at the end of the document without allocating a full new Text string.
    /// </summary>
    public void AppendText(string? text, bool scrollToCaret = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }
        _editor.SetCaret(_document.TextLength);
        InsertText(text);
        if (scrollToCaret)
        {
            EnsureCaretVisible();
        }
    }

    public void ReplaceSelection(string? text)
    {
        if (IsReadOnly)
        {
            return;
        }
        InsertText(text);
        EnsureCaretVisible();
    }

    public void Undo()
    {
        if (!IsReadOnly)
        {
            _editor.Undo();
            EnsureCaretVisible();
        }
    }

    public void Redo()
    {
        if (!IsReadOnly)
        {
            _editor.Redo();
            EnsureCaretVisible();
        }
    }

    public void Copy()
    {
        if (SupportsClipboardCopy && _editor.Selection.Length > 0)
        {
            CopyToClipboardCore();
        }
    }

    public void Cut()
    {
        if (IsReadOnly || !SupportsClipboardCopy || _editor.Selection.Length == 0)
        {
            return;
        }
        CutToClipboardCore();
    }

    public void Paste()
    {
        if (!IsReadOnly && TryGetClipboardText(out string text))
        {
            PasteFromClipboardCore(text);
        }
    }

    /// <summary>
    /// Pastes the clipboard text at the selection without blocking while it is read. Nothing is pasted when the
    /// text, the selection, the window or the availability of the control changed in the meantime.
    /// </summary>
    public async ValueTask PasteAsync(CancellationToken cancellationToken = default)
    {
        if (!IsReadOnly && ResolveClipboard() is IClipboardService clipboard)
        {
            await PasteFromAsync(clipboard, cancellationToken);
        }
    }

    private async ValueTask PasteFromAsync(IClipboardService clipboard, CancellationToken cancellationToken)
    {
        var document = _document;
        long version = document.Version;
        var selection = _editor.Selection;
        var root = FindVisualRoot();
        bool isUsable = IsEffectivelyEnabled && IsVisible;

        string? text = await clipboard.GetTextAsync(cancellationToken);
        if (text is null
            || IsReadOnly
            || !ReferenceEquals(document, _document)
            || version != document.Version
            || selection != _editor.Selection
            || !ReferenceEquals(root, FindVisualRoot())
            || isUsable != (IsEffectivelyEnabled && IsVisible))
        {
            return;
        }

        PasteFromClipboardCore(text);
    }

    /// <summary>Whether the control offers its selection to the clipboard at all.</summary>
    // Off by default so a masking control never advertises a cut that would only delete.
    private protected virtual bool SupportsClipboardCopy => false;

    /// <summary>
    /// The text a clipboard copy exposes. Null by default: only controls that surface their
    /// document text (TextBox, MultiLineTextBox) opt in, so masking controls are safe without overrides.
    /// </summary>
    private protected virtual string? GetClipboardCopyText() => null;

    /// <summary>Writes the selection to the clipboard when the control exposes copyable text.</summary>
    private protected virtual void CopyToClipboardCore()
    {
        if (GetClipboardCopyText() is string text)
        {
            TrySetClipboardText(text);
        }
    }

    /// <summary>Cuts the selection; the clipboard write follows the copy opt-in.</summary>
    private protected virtual void CutToClipboardCore()
    {
        CopyToClipboardCore();
        _editor.ReplaceSelection(string.Empty);
    }

    /// <summary>Inserts clipboard text at the selection after per-control normalization.</summary>
    private protected virtual void PasteFromClipboardCore(string text)
    {
        InsertText(NormalizePastedText(text));
        EnsureCaretVisible();
    }

    /// <summary>Per-control paste normalization (single-line controls convert newlines to spaces).</summary>
    private protected virtual string NormalizePastedText(string text) => text;

    /// <summary>
    /// Handles the shared primary-modifier editing shortcuts. Returns whether the key was consumed.
    /// </summary>
    private protected bool HandlePrimaryKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Home:
                _editor.SetCaret(0, e.ShiftKey);
                return true;
            case Key.End:
                _editor.SetCaret(_document.TextLength, e.ShiftKey);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Draws clause-segmented IME composition underlines using caret geometry from the view.
    /// Wrapped segments underline to <paramref name="wrapRightEdge"/> on their starting line.
    /// </summary>
    private protected void DrawCompositionUnderlines(IGraphicsContext context, double wrapRightEdge)
    {
        if (!_editor.IsComposing || _compositionLength <= 0)
        {
            return;
        }

        var color = Foreground;
        int index = 0;
        while (index < _compositionLength)
        {
            var attr = GetCompositionAttr(index);
            var startRect = GetCharRectInWindow(_compositionStart + index);
            double lineY = startRect.Y;

            int segmentEnd = index + 1;
            var endRect = GetCharRectInWindow(_compositionStart + segmentEnd);
            while (segmentEnd < _compositionLength && GetCompositionAttr(segmentEnd) == attr && endRect.Y == lineY)
            {
                segmentEnd++;
                endRect = GetCharRectInWindow(_compositionStart + segmentEnd);
            }

            double endX = endRect.Y == lineY ? endRect.X : wrapRightEdge;
            DrawCompositionUnderline(context, startRect.X, endX, lineY + startRect.Height, color, attr);
            index = segmentEnd;
        }
    }

    private CompositionAttr GetCompositionAttr(int offsetInComposition)
        => _compositionAttributes is { Length: > 0 } attrs && offsetInComposition < attrs.Length
            ? attrs[offsetInComposition]
            : CompositionAttr.Input;

    private static void DrawCompositionUnderline(
        IGraphicsContext context, double startX, double endX, double y, Color color, CompositionAttr attr)
    {
        double thickness = attr is CompositionAttr.TargetConverted or CompositionAttr.TargetNotConverted ? 2 : 1;
        bool dashed = attr is CompositionAttr.Input or CompositionAttr.TargetNotConverted;

        if (!dashed)
        {
            context.DrawLine(new Point(startX, y), new Point(endX, y), color, thickness, pixelSnap: true);
            return;
        }

        const double DASH = 3;
        const double GAP = 2;
        double x = startX;
        while (x < endX)
        {
            double dashEnd = Math.Min(x + DASH, endX);
            context.DrawLine(new Point(x, y), new Point(dashEnd, y), color, thickness, pixelSnap: true);
            x = dashEnd + GAP;
        }
    }

    /// <summary>Per-control typed-text normalization (single-line controls drop newline characters).</summary>
    private protected virtual string NormalizeTypedText(string text) => text;

    /// <summary>Per-control normalization of externally assigned mirror-property text.</summary>
    private protected virtual string NormalizeExternalText(string text) => text;

    internal string NormalizeDocumentText(string value) => NormalizeExternalText(_document.Normalize(value));

    /// <summary>
    /// Applies an externally assigned mirror-property value to the document. Control text
    /// property callbacks route here.
    /// </summary>
    private protected void ApplyExternalTextCore(string value)
    {
        if (_syncingText)
        {
            return;
        }
        _syncingText = true;
        try
        {
            _editor.CommitComposition();
            string normalized = NormalizeDocumentText(value);
            long versionBefore = _document.Version;
            _document.SetText(normalized);
            _textSnapshot = normalized;
            _textSnapshotVersion = _document.Version;

            // SetText is a no-op for equal content; assigning the text the document already holds must
            // not throw the undo history away or move the caret.
            if (_document.Version != versionBefore)
            {
                _editor.ClearHistory();
                _editor.SetCaret(Math.Min(_editor.CaretPosition, _document.TextLength));

                // A position bound before its text was there is reached now.
                CoerceValue(CaretPositionProperty);
            }
        }
        finally
        {
            _syncingText = false;
        }
    }

    /// <summary>
    /// Assigns <paramref name="value"/> through a control's text setter: the document is updated first
    /// and the mirror property follows, so the assignment lands even when the stored mirror value is
    /// stale and equal to <paramref name="value"/>.
    /// </summary>
    private protected void SetExternalText(MewProperty<string> mirror, string value)
    {
        // The mirror is only committed back on document changes when something observes it, so its
        // stored value can lag the document; SetValue's change check would then drop a real assignment.
        ApplyExternalTextCore(value);
        _syncingText = true;
        try
        {
            SetValue(mirror, value);
        }
        finally
        {
            _syncingText = false;
        }

        // The source of a two-way binding can keep another text than the one it was given.
        string kept = GetValue(mirror);
        if (!string.Equals(kept, value, StringComparison.Ordinal))
        {
            ApplyExternalTextCore(kept);
        }
    }

    /// <summary>Swaps the backing document; session state resets while control identity and subscribers survive.</summary>
    private protected void ReplaceDocumentCore(EditableTextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_editor.IsComposing)
        {
            _editor.CancelComposition();
        }
        _compositionStart = 0;
        _compositionLength = 0;
        _compositionAttributes = null;
        _document.Changed -= OnDocumentTextChanged;
        _document.UndoAvailabilityChanged -= SyncUndoMirrors;
        _editor.StateChanged -= SyncSelectionMirrors;
        _document = document;
        _editor = new TextEditorSession(document);
        _document.Changed += OnDocumentTextChanged;
        _document.UndoAvailabilityChanged += SyncUndoMirrors;
        _editor.StateChanged += SyncSelectionMirrors;
        _textSnapshotVersion = -1;
        SyncUndoMirrors();
        SyncSelectionMirrors();
        if (TextSyncProperty is MewProperty<string> mirror)
        {
            _syncingText = true;
            try
            {
                SetValue(mirror, GetTextSnapshot());
            }
            finally
            {
                _syncingText = false;
            }
        }
    }

    private protected string GetTextSnapshot()
    {
        if (_textSnapshotVersion != _document.Version)
        {
            _textSnapshot = _document.ToString();
            _textSnapshotVersion = _document.Version;
        }
        return _textSnapshot;
    }

    private void OnDocumentTextChanged(TextChange change)
    {
        _textSnapshotVersion = -1;
        string? currentText = null;
        var mirror = TextSyncProperty;
        if (!_syncingText && mirror is not null && (HasPropertyBinding(mirror.Id) || HasTextChangedSubscribers))
        {
            _syncingText = true;
            try
            {
                currentText = _document.ToString();
                CommitTargetValue(mirror, currentText);
            }
            finally
            {
                _syncingText = false;
            }
        }
        if (HasTextChangedSubscribers && !HotReload.HotReloadState.IsRestoring(this))
        {
            currentText ??= _document.ToString();
            RaiseTextChanged(currentText);
        }
        if (Automation.AutomationGate.IsSupported)
        {
            (AutomationPeerIfCreated as Automation.TextBoxAutomationPeer)?.OnOwnerTextChanged();
        }
        UpdatePlaceholderVisibility();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Whether raising the text-changed notification is worth materializing the full text.</summary>
    private protected virtual bool HasTextChangedSubscribers => TextChanged is not null;

    /// <summary>Raises the text-changed notification. Masking controls redirect it (e.g. PasswordChanged).</summary>
    private protected virtual void RaiseTextChanged(string text) => TextChanged?.Invoke(text);

    private void SyncSelectionMirrors()
    {
        var selection = _editor.Selection;
        SetValue(SelectionStartPropertyKey, selection.Start);
        SetValue(SelectionLengthPropertyKey, selection.Length);
        // Applying shorter text clamps the session before CoerceValue runs. This is not
        // a caret edit: keep the raw candidate and its source until coercion catches up.
        int position = GetValue(CaretPositionProperty);
        if (_syncingText)
        {
            position = Math.Min(position, _document.TextLength);
        }
        if (position != _editor.CaretPosition)
        {
            CommitTargetValue(CaretPositionProperty, _editor.CaretPosition);
        }

        ResetCaretBlink();
        InvalidateSelection();
    }

    private void SyncUndoMirrors()
    {
        SetValue(CanUndoPropertyKey, _editor.CanUndo);
        SetValue(CanRedoPropertyKey, _editor.CanRedo);
    }

    protected override void OnGotFocus()
    {
        base.OnGotFocus();
        StartCaretBlink();
        if (ImeMode != ImeMode.Auto && FindVisualRoot() is Window { Backend: not null } window)
        {
            window.Backend.SetImeMode(ImeMode);
        }
    }

    protected override void OnLostFocus()
    {
        StopCaretBlink();
        SetValue(CaretVisiblePropertyKey, true);
        if (_editor.IsComposing) _editor.CommitComposition();
        if (ImeMode != ImeMode.Auto && FindVisualRoot() is Window { Backend: not null } window)
        {
            window.Backend.SetImeMode(ImeMode.Auto);
        }
        base.OnLostFocus();
    }

    private void StartCaretBlink()
    {
        if (_caretTimer == null)
        {
            _caretTimer = new DispatcherTimer(_caretBlinkInterval);
            _caretTimer.Tick += OnCaretTimerTick;
        }

        ResetCaretBlink();
        _caretTimer.Interval = _caretBlinkInterval;
        _caretTimer.Start();
    }

    private void StopCaretBlink() => _caretTimer?.Stop();

    private void ResetCaretBlink()
    {
        _caretResetTimestamp = Stopwatch.GetTimestamp();
        SetValue(CaretVisiblePropertyKey, true);
    }

    private void OnCaretTimerTick()
    {
        // Input postpones the next blink. Keep the pending tick and rearm it only after it fires.
        var remaining = _caretBlinkInterval - Stopwatch.GetElapsedTime(_caretResetTimestamp);
        if (remaining > TimeSpan.Zero)
        {
            _caretTimer!.Interval = remaining;
            return;
        }

        _caretTimer!.Interval = _caretBlinkInterval;
        OnCaretBlink();
    }

    private void OnCaretBlink() => SetValue(CaretVisiblePropertyKey, !CaretVisible);

    /// <summary>
    /// Discards what the caret drawing produced. Overridden where the caret is a layer entry, so a
    /// host that caches its layers repaints that one alone rather than the whole stack.
    /// </summary>
    private protected virtual void InvalidateCaret() => InvalidateVisual();

    /// <summary>
    /// Discards what the caret or selection moving changes. Overridden where the layers are cached
    /// apart, so the glyphs stay recorded when only the caret, the selection or the line highlight move.
    /// </summary>
    private protected virtual void InvalidateSelection() => InvalidateVisual();

    protected override void OnDispose()
    {
        StopCaretBlink();
        _document.Changed -= OnDocumentTextChanged;
        _document.UndoAvailabilityChanged -= SyncUndoMirrors;
        _editor.StateChanged -= SyncSelectionMirrors;
        base.OnDispose();
    }

    private ContextMenu? _defaultContextMenu;

    // The selection the current mouse or key gesture started from, null outside one.
    private TextRange? _gestureStartSelection;

    // Selecting from code is not the user's selection, so the running gesture must not publish it.
    private void ExcludeSelectionFromGesture()
    {
        if (_gestureStartSelection is not null)
        {
            _gestureStartSelection = _editor.Selection;
        }
    }

    private void SelectAllByUser()
    {
        _gestureStartSelection = _editor.Selection;
        _editor.SelectAll();
        PublishGestureSelection();
    }

    private void PublishGestureSelection()
    {
        var start = _gestureStartSelection;
        _gestureStartSelection = null;
        if (start is not null
            && start != _editor.Selection
            && _editor.Selection.Length > 0
            && SupportsClipboardCopy
            && PrimarySelection.IsSupported)
        {
            PrimarySelection.Publish(GetClipboardCopyText());
        }
    }

    /// <summary>Moves the caret to a point in the control's own coordinates.</summary>
    private protected virtual void SetCaretFromPoint(Point point, bool extend)
    {
    }

    private async void PastePrimarySelection(IClipboardService source, Point position)
    {
        Focus();
        SetCaretFromPoint(position, extend: false);
        await PasteFromAsync(source, CancellationToken.None);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // Held keys repeat, so the gesture lasts until a key comes up.
        _gestureStartSelection ??= _editor.Selection;
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        PublishGestureSelection();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButton.Left)
        {
            PublishGestureSelection();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButton.Left)
        {
            _gestureStartSelection = _editor.Selection;
        }

        base.OnMouseDown(e);
        if (e.Handled || !IsEffectivelyEnabled)
        {
            return;
        }

        if (e.Button == MouseButton.Middle && !IsReadOnly && PrimarySelection.PasteSource is IClipboardService source)
        {
            e.Handled = true;
            PastePrimarySelection(source, TransformFromRoot(e.Position));
            return;
        }

        if (e.Button != MouseButton.Right)
        {
            return;
        }

        // A user-assigned context menu is shown by the shared Control path instead.
        if (ContextMenu != null)
        {
            return;
        }

        ShowDefaultTextContextMenu(e.Position);
        e.Handled = true;
    }

    private protected virtual void ShowDefaultTextContextMenu(Point positionInWindow)
    {
        var menu = _defaultContextMenu ??= new ContextMenu();
        TextContextMenu.Show(menu, this, positionInWindow,
            StandardCommands.Undo,
            StandardCommands.Redo,
            StandardCommands.Cut,
            StandardCommands.Copy,
            StandardCommands.Paste,
            StandardCommands.SelectAll);
    }

    private protected bool TrySetClipboardText(string text)
        => (ClipboardService ?? (Application.IsRunning ? Application.Current.PlatformServices.Clipboard : null))
            ?.TrySetText(text) == true;

    private protected bool TryGetClipboardText(out string text)
    {
        text = string.Empty;
        var clipboard = ResolveClipboard();
        return clipboard is not null && clipboard.TryGetText(out text);
    }

    private bool ClipboardHasText()
    {
        var clipboard = ResolveClipboard();
        return clipboard is not null && clipboard.HasText();
    }

    private IClipboardService? ResolveClipboard()
        => ClipboardService ?? (Application.IsRunning ? Application.Current.PlatformServices.Clipboard : null);

    /// <summary>
    /// Returns the rectangle at the given character index in window coordinates (DIPs).
    /// </summary>
    public abstract Rect GetCharRectInWindow(int charIndex);

    /// <summary>Scrolls the view so the caret is visible.</summary>
    private protected abstract void EnsureCaretVisible();

    bool ITextCompositionClient.IsComposing => _editor.IsComposing;
    int ITextCompositionClient.CompositionStartIndex => _compositionStart;

    int ITextCompositionEditor.CompositionLength => _compositionLength;
    (int Start, int End) ITextCompositionEditor.SelectionRange
        => (_editor.Selection.Start, _editor.Selection.Start + _editor.Selection.Length);
    void ITextCompositionEditor.SetSelectionRangeForPlatform(int start, int end)
        => _editor.SetSelection(Math.Min(start, end), Math.Abs(end - start));
    int ITextCompositionEditor.TextLength => _document.TextLength;
    string ITextCompositionEditor.GetTextSubstring(int start, int length) => _document.GetText(start, length);

    void ITextCompositionEditor.CommitActiveComposition()
    {
        if (!_editor.IsComposing) return;
        // Through the same door typed text uses, which removes the preedit and inserts the result:
        // platforms differ in how they deliver a commit (some send the result as text input while
        // the preedit is still up, others commit what is already there), and a subscriber has to
        // see one contract either way. HandleTextInput does the preedit removal itself.
        string composed = _compositionLength > 0
            ? _document.GetText(_compositionStart, _compositionLength)
            : string.Empty;
        if (composed.Length > 0)
        {
            ((ITextInputClient)this).HandleTextInput(new TextInputEventArgs(composed));
            return;
        }
        _editor.CommitComposition();
        _compositionLength = 0;
        _compositionAttributes = null;
        EnsureCaretVisible();
    }

    void ITextInputClient.HandleTextInput(TextInputEventArgs e)
    {
        // Win32 forwards the IME result string through TextInput while the preedit is still
        // active; the preedit must be removed, not committed, or the candidate doubles up. It goes
        // before the event, so a subscriber that edits the document itself, or reads it, sees the
        // document without the preedit.
        if (_editor.IsComposing && !IsReadOnly && NormalizeTypedText(e.Text ?? string.Empty).Length > 0)
        {
            _editor.CancelComposition();
            _compositionLength = 0;
            _compositionAttributes = null;
        }
        TextInput?.Invoke(e);
        if (e.Handled || IsReadOnly) return;
        string text = NormalizeTypedText(e.Text ?? string.Empty);
        if (text.Length == 0)
        {
            e.Handled = true;
            return;
        }
        InsertText(text);
        EnsureCaretVisible();
        e.Handled = true;
    }

    void ITextCompositionClient.HandleTextCompositionStart(TextCompositionEventArgs e)
    {
        TextCompositionStart?.Invoke(e);
        if (e.Handled || IsReadOnly) return;
        _editor.BeginComposition();
        _compositionStart = _editor.CaretPosition;
        _compositionLength = 0;
    }

    void ITextCompositionClient.HandleTextCompositionUpdate(TextCompositionEventArgs e)
    {
        TextCompositionUpdate?.Invoke(e);
        if (e.Handled || IsReadOnly) return;
        if (!_editor.IsComposing)
        {
            _editor.BeginComposition();
            _compositionStart = _editor.CaretPosition;
        }
        UpdateCompositionText(e.Text);
        _compositionAttributes = e.Attributes;
        EnsureCaretVisible();
    }

    void ITextCompositionClient.HandleTextCompositionEnd(TextCompositionEventArgs e)
    {
        TextCompositionEnd?.Invoke(e);
        if (e.Handled || IsReadOnly) return;
        if (!string.IsNullOrEmpty(e.Text))
        {
            UpdateCompositionText(e.Text);
        }
        _editor.CommitComposition();
        _compositionLength = 0;
        _compositionAttributes = null;
        EnsureCaretVisible();
    }

    private protected void InsertText(string? value)
    {
        string text = _document.Normalize(value);
        if (MaxLength > 0)
        {
            int remaining = MaxLength - (_document.TextLength - _editor.Selection.Length);
            if (remaining <= 0)
            {
                return;
            }
            if (text.Length > remaining)
            {
                text = TruncateAtTextElementBoundary(text, remaining);
            }
        }
        if (text.Length > 0)
        {
            _editor.EnterText(text);
        }
    }

    private void UpdateCompositionText(string? value)
    {
        string text = _document.Normalize(value);
        if (MaxLength > 0)
        {
            int remaining = MaxLength - (_document.TextLength - _compositionLength);
            text = remaining <= 0
                ? string.Empty
                : TruncateAtTextElementBoundary(text, remaining);
        }
        _editor.UpdateComposition(text);
        _compositionLength = text.Length;
    }

    private protected static string TruncateAtTextElementBoundary(string text, int maximumLength)
    {
        if (maximumLength <= 0)
        {
            return string.Empty;
        }
        if (text.Length <= maximumLength)
        {
            return text;
        }

        int[] boundaries = StringInfo.ParseCombiningCharacters(text);
        int boundaryIndex = Array.BinarySearch(boundaries, maximumLength);
        int length = boundaryIndex >= 0
            ? maximumLength
            : boundaries[Math.Max(0, ~boundaryIndex - 1)];
        return length == 0 ? string.Empty : text[..length];
    }
}
