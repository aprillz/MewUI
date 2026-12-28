using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Input;

namespace Aprillz.MewUI.HotReload;

/// <summary>
/// The editor's document and selection can differ from the winning property candidates.
/// Keep their provenance so a style refresh cannot turn into an apparent user edit.
/// </summary>
internal sealed class HotReloadText
{
    // These immutable defaults never reference an editor, its document or application text.
    private static readonly HotReloadText EmptySingle = new(typeof(TextBox), true, string.Empty, default);
    private static readonly HotReloadText EmptyMulti = new(typeof(MultiLineTextBox), true, string.Empty, default);
    private static readonly HotReloadText ExternalSingle = new(typeof(TextBox), false, null, default);
    private static readonly HotReloadText ExternalMulti = new(typeof(MultiLineTextBox), false, null, default);

    private readonly Type _type;
    private readonly bool _ownsText;
    private readonly string? _text;
    private readonly (int Anchor, int Caret) _selection;
    private readonly HotReloadProperty _textProperty;
    private readonly HotReloadProperty _caretProperty;
    private readonly bool _documentEdited;

    private HotReloadText(Type type, bool ownsText, string? text, (int Anchor, int Caret) selection,
        HotReloadProperty textProperty = default, HotReloadProperty caretProperty = default, bool documentEdited = false)
    {
        _type = type;
        _ownsText = ownsText;
        _text = text;
        _selection = selection;
        _textProperty = textProperty;
        _caretProperty = caretProperty;
        _documentEdited = documentEdited;
    }

    internal static HotReloadText? Capture(Element element) => Capture(element, original: null);

    internal static HotReloadText? Capture(Element element, HotReloadText? original)
        => CaptureCore(element, original, baseline: false);

    internal static HotReloadText? CaptureBaseline(Element element) => CaptureBaseline(element, previous: null);

    internal static HotReloadText? CaptureBaseline(Element element, HotReloadText? previous)
        => CaptureCore(element, previous, baseline: true);

    private static HotReloadText? CaptureCore(Element element, HotReloadText? previous, bool baseline)
    {
        // Never inspect a password or a custom editor.
        if (element is not (TextBox or MultiLineTextBox))
        {
            return null;
        }

        var box = (TextBase)element;
        bool ownsText = OwnsText(box);
        var selection = ReadSelection(box);
        var caret = HotReloadProperty.Capture(box, TextBase.CaretPositionProperty);
        var mirror = ownsText ? HotReloadProperty.Capture(box, TextProperty(box)) : default;
        if (selection == (0, 0) && caret.SameAs(default) && mirror.SameAs(default))
        {
            if (ownsText && ((ITextCompositionEditor)box).TextLength == 0)
            {
                return box is TextBox ? EmptySingle : EmptyMulti;
            }
            if (baseline && !ownsText)
            {
                return box is TextBox ? ExternalSingle : ExternalMulti;
            }
        }

        // For externally managed text, only a changed selection needs a snapshot of the text.
        var reusable = previous != null && previous._type == box.GetType() &&
            previous._ownsText == ownsText && previous._selection == selection &&
            previous._caretProperty.SameAs(caret) && previous._textProperty.SameAs(mirror) ? previous : null;
        if (!ownsText && reusable is { _text: null })
        {
            return reusable;
        }

        string? text = baseline && !ownsText ? null : ReadText(box);
        bool documentEdited = ownsText && DocumentDiffersFromMirror(box, text!);
        return reusable != null && reusable._text == text && reusable._documentEdited == documentEdited
            ? reusable : new HotReloadText(box.GetType(), ownsText, text, selection, mirror, caret, documentEdited);
    }

    internal void Restore(Element element, HotReloadText? original, HotReloadText? rebuilt)
    {
        if (ReferenceEquals(this, original) || ReferenceEquals(this, rebuilt) || _text == null ||
            element is not TextBase box || box.GetType() != _type || rebuilt == null || rebuilt._type != _type)
        {
            return;
        }

        string? draft = GetDraft(original, rebuilt);
        var currentSelection = ReadSelection(box);
        var requested = GetSelection(original, rebuilt, box, currentSelection);
        if (draft == null && requested == null)
        {
            return;
        }

        string current = ReadText(box);
        if (draft != null && CanWriteDraft(box, rebuilt, current, draft))
        {
            // A genuine edit must survive the style pass that follows tree replacement, even
            // if the rebuilt editor has not received its first style yet.
            if (box is TextBox single)
            {
                single.Text = draft;
            }
            else
            {
                ((MultiLineTextBox)box).Text = draft;
            }
            current = ReadText(box);
        }

        // A bound text can recover a selection on equal content. Never write a bound caret.
        var selection = requested ?? currentSelection;
        if ((requested == null && selection.Anchor == selection.Caret) || current != (draft ?? _text) ||
            HotReloadProperty.HasBinding(box, TextBase.CaretPositionProperty) ||
            selection.Anchor > current.Length || selection.Caret > current.Length)
        {
            return;
        }

        if (ReadSelection(box) != selection)
        {
            if (selection.Anchor <= selection.Caret)
            {
                box.Select(selection.Anchor, selection.Caret - selection.Anchor);
            }
            else
            {
                box.MoveCaret(selection.Anchor, extendSelection: false);
                box.MoveCaret(selection.Caret, extendSelection: true);
            }
        }

        // Moving to the caret a style already displays does not commit a local candidate.
        if (requested != null && _caretProperty.IsLocal && box.CaretPosition == selection.Caret &&
            HotReloadProperty.Capture(box, TextBase.CaretPositionProperty) is { IsLocal: false, IsBound: false })
        {
            box.SetCurrentValue(TextBase.CaretPositionProperty, selection.Caret);
        }
    }

    private string? GetDraft(HotReloadText? original, HotReloadText rebuilt)
    {
        if (!_ownsText || !rebuilt._ownsText || original == null || original._type != _type || !original._ownsText ||
            !original._textProperty.CanRestoreOver(rebuilt._textProperty) ||
            ((original._documentEdited || rebuilt._documentEdited) && original._text != rebuilt._text))
        {
            return null;
        }

        // Without a listener, editing the document leaves the Text property untouched.
        if (_documentEdited || (original._documentEdited && original._textProperty.SameAs(_textProperty)))
        {
            return original._text != _text ? _text : null;
        }

        if (!_textProperty.IsLocal || original._textProperty.CanRestoreOver(_textProperty))
        {
            return null;
        }

        // An animation may cover a local edit. The displayed frame is never the draft.
        return _textProperty.IsAnimated ? _textProperty.RawValue as string : _text;
    }

    private static bool CanWriteDraft(TextBase box, HotReloadText rebuilt, string current, string draft)
    {
        if (!OwnsText(box) || (box.MaxLength > 0 && draft.Length > box.MaxLength) ||
            (HotReloadProperty.HasBinding(box, TextBase.CaretPositionProperty) && box.CaretPosition > draft.Length) ||
            box.NormalizeDocumentText(draft) != draft)
        {
            return false;
        }

        // Another control may have set a local value or edited this document since the build.
        var now = HotReloadProperty.Capture(box, TextProperty(box));
        return rebuilt._textProperty.CanRestoreOver(now) && (current != draft || !now.IsLocal) &&
            (current == rebuilt._text || !DocumentDiffersFromMirror(box, current));
    }

    private (int Anchor, int Caret)? GetSelection(HotReloadText? original, HotReloadText rebuilt,
        TextBase box, (int Anchor, int Caret) current)
    {
        var prior = original?._caretProperty ?? default;
        var before = original?._selection ?? default;
        var now = HotReloadProperty.Capture(box, TextBase.CaretPositionProperty);
        // Populating a document by editing also moves its caret. For these initializers
        // the selection itself identifies a change, including a change of active end.
        bool editedInitializer = rebuilt._documentEdited || original?._documentEdited == true;
        if (_caretProperty.IsBound || prior.IsBound || rebuilt._caretProperty.IsBound ||
            !rebuilt._caretProperty.CanRestoreOver(now) ||
            (current != rebuilt._selection && (now.IsLocal || current.Anchor != current.Caret)) ||
            (editedInitializer ? before != rebuilt._selection : !prior.CanRestoreOver(rebuilt._caretProperty)) ||
            (rebuilt._selection.Anchor != rebuilt._selection.Caret && before != rebuilt._selection))
        {
            return null;
        }

        if (_caretProperty.IsLocal && !prior.CanRestoreOver(_caretProperty))
        {
            if (_caretProperty.IsAnimated && _caretProperty.RawValue is int raw)
            {
                return (raw, raw);
            }
            return _selection;
        }

        return !_caretProperty.IsTransient && _selection != before &&
            (_selection.Anchor != _selection.Caret || (_selection.Caret == before.Caret && before.Anchor != before.Caret))
            ? _selection : null;
    }

    private static bool OwnsText(TextBase box) => !box.IsReadOnly && (box is TextBox ||
        box is MultiLineTextBox { OwnsDocument: true, EditableRegions: null } &&
            !HotReloadProperty.HasBinding(box, MultiLineTextBox.DocumentProperty)) &&
        !HotReloadProperty.HasBinding(box, TextProperty(box));

    private static MewProperty<string> TextProperty(TextBase box)
        => box is TextBox ? TextBox.TextProperty : MultiLineTextBox.TextProperty;

    private static bool DocumentDiffersFromMirror(TextBase box, string text)
    {
        string mirror = box.GetValue(TextProperty(box));
        return mirror != text && box.NormalizeDocumentText(mirror) != text;
    }

    private static string ReadText(TextBase box) => box is TextBox single ? single.Text : ((MultiLineTextBox)box).Text;

    private static (int Anchor, int Caret) ReadSelection(TextBase box)
    {
        int start = box.SelectionStart;
        int caret = box.CaretPosition;
        return (start == caret ? start + box.SelectionLength : start, caret);
    }
}
