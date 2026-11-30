using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Automation;

/// <summary>
/// Describes one element to assistive technology and automation clients: its role, name, state, position, its
/// place in the automation tree, and the patterns it supports. A peer supports a pattern by implementing its
/// interface, such as <see cref="IInvokeProvider"/>.
/// </summary>
/// <remarks>Peers are used on the UI thread only.</remarks>
public abstract class AutomationPeer
{
    public AutomationControlType GetControlType() => GetControlTypeCore();

    /// <summary>The name a reader announces; empty when the element has none.</summary>
    public string GetName() => GetNameCore();

    public string GetAutomationId() => GetAutomationIdCore();

    public string GetHelpText() => GetHelpTextCore();

    /// <summary>How a change of the element's text is announced while the user is elsewhere.</summary>
    public AutomationLiveSetting GetLiveSetting() => GetLiveSettingCore();

    /// <summary>A short state announced after the value; empty when the element has none.</summary>
    public string GetItemStatus() => GetItemStatusCore();

    /// <summary>The position in the element's set, counted from 1, or -1 when unknown.</summary>
    public int GetPositionInSet() => GetPositionInSetCore();

    /// <summary>The number of items in the element's set, or -1 when unknown.</summary>
    public int GetSizeOfSet() => GetSizeOfSetCore();

    public AutomationHeadingLevel GetHeadingLevel() => GetHeadingLevelCore();

    public bool IsRequiredForForm() => IsRequiredForFormCore();

    /// <summary>The control type in the user's language; empty for the standard one.</summary>
    public string GetLocalizedControlType() => GetLocalizedControlTypeCore();

    public bool IsEnabled() => IsEnabledCore();

    /// <summary>True when the element cannot be seen: it or an ancestor is hidden, or it has no area.</summary>
    public bool IsOffscreen() => IsOffscreenCore();

    public bool IsKeyboardFocusable() => IsKeyboardFocusableCore();

    public bool HasKeyboardFocus() => HasKeyboardFocusCore();

    /// <summary>The element's bounds in its window's client area, in DIPs.</summary>
    public Rect GetBoundingRectangle() => GetBoundingRectangleCore();

    /// <summary>The window whose client area <see cref="GetBoundingRectangle"/> is measured in.</summary>
    public Window? GetWindow() => GetWindowCore();

    public AutomationPeer? GetParent() => GetParentCore();

    /// <summary>The peers directly below this one, in reading order.</summary>
    public IReadOnlyList<AutomationPeer> GetChildren() => GetChildrenCore();

    public void SetFocus() => SetFocusCore();

    /// <summary>The pattern <typeparamref name="T"/> this peer supports, or null.</summary>
    public T? GetProvider<T>() where T : class => this as T;

    protected abstract AutomationControlType GetControlTypeCore();

    protected abstract string GetNameCore();

    protected abstract string GetAutomationIdCore();

    protected abstract string GetHelpTextCore();

    protected virtual AutomationLiveSetting GetLiveSettingCore() => AutomationLiveSetting.Off;

    protected virtual string GetItemStatusCore() => string.Empty;

    protected virtual int GetPositionInSetCore() => -1;

    protected virtual int GetSizeOfSetCore() => -1;

    protected virtual AutomationHeadingLevel GetHeadingLevelCore() => AutomationHeadingLevel.None;

    protected virtual bool IsRequiredForFormCore() => false;

    protected virtual string GetLocalizedControlTypeCore() => string.Empty;

    protected abstract bool IsEnabledCore();

    protected abstract bool IsOffscreenCore();

    protected abstract bool IsKeyboardFocusableCore();

    protected abstract bool HasKeyboardFocusCore();

    protected abstract Rect GetBoundingRectangleCore();

    protected abstract Window? GetWindowCore();

    protected abstract AutomationPeer? GetParentCore();

    protected abstract IReadOnlyList<AutomationPeer> GetChildrenCore();

    protected abstract void SetFocusCore();

    /// <summary>Announces a change of <paramref name="property"/> to automation clients.</summary>
    protected void RaisePropertyChangedEvent(AutomationProperty property, object? oldValue, object? newValue)
    {
        if (AutomationEvents.HasSinks)
        {
            AutomationEvents.RaisePropertyChanged(this, property, oldValue, newValue);
            if (property == AutomationProperty.NameProperty || property == AutomationProperty.ValueProperty ||
                property == AutomationProperty.ItemStatusProperty)
            {
                AnnounceLiveRegion();
            }
        }
    }

    /// <summary>Announces the closest live region the change happened in.</summary>
    private void AnnounceLiveRegion()
    {
        for (var peer = this; peer != null; peer = peer.GetParent())
        {
            if (peer.GetLiveSetting() != AutomationLiveSetting.Off)
            {
                AutomationEvents.RaiseEvent(peer, AutomationEventKind.LiveRegionChanged);
                return;
            }
        }
    }

    /// <summary>Has readers speak a text that belongs to no change of the element, such as the result of an action.</summary>
    /// <param name="kind">What the text is about.</param>
    /// <param name="processing">The order readers speak it in.</param>
    /// <param name="text">The text to speak.</param>
    /// <param name="activityId">
    /// Identifies the activity, so a newer text can replace an older one of the same activity that was not spoken yet.
    /// </param>
    public void RaiseNotification(
        AutomationNotificationKind kind,
        AutomationNotificationProcessing processing,
        string text,
        string activityId)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(activityId);
        if (AutomationEvents.HasSinks)
        {
            AutomationEvents.RaiseNotification(this, kind, processing, text, activityId);
        }
    }

    /// <summary>Announces that this peer's children changed.</summary>
    protected void RaiseStructureChangedEvent()
    {
        if (AutomationEvents.HasSinks)
        {
            AutomationEvents.RaiseStructureChanged(this);
        }
    }

    /// <summary>Announces that this peer's element received keyboard focus.</summary>
    protected void RaiseFocusChangedEvent()
    {
        if (AutomationEvents.HasSinks)
        {
            AutomationEvents.RaiseFocusChanged(this);
        }
    }

    internal virtual void NotifyOwnerPropertyChanged(MewProperty property)
    {
    }

    internal void RaiseStructureChangedFromTree() => RaiseStructureChangedEvent();

    internal void RaiseFocusChangedFromTree() => RaiseFocusChangedEvent();

    internal void RaiseEventFromTree(AutomationEventKind kind)
    {
        if (AutomationEvents.HasSinks)
        {
            AutomationEvents.RaiseEvent(this, kind);
        }
    }
}
