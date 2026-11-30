namespace Aprillz.MewUI.Automation;

/// <summary>A moment in an element's life that readers announce, apart from property, structure, and focus changes.</summary>
internal enum AutomationEventKind
{
    MenuOpened,
    MenuClosed,
    ToolTipOpened,
    ToolTipClosed,
    TextChanged,
    TextSelectionChanged,
    LiveRegionChanged,
}

/// <summary>Receives the automation tree's change notifications; each consumer of the tree registers one.</summary>
internal interface IAutomationEventSink
{
    void OnPropertyChanged(AutomationPeer peer, AutomationProperty property, object? oldValue, object? newValue);

    void OnStructureChanged(AutomationPeer peer);

    void OnFocusChanged(AutomationPeer peer);

    void OnEvent(AutomationPeer peer, AutomationEventKind kind);

    void OnNotification(AutomationPeer peer, AutomationNotificationKind kind, AutomationNotificationProcessing processing, string text, string activityId);
}

/// <summary>Fans automation events out to the registered sinks. Used on the UI thread only.</summary>
internal static class AutomationEvents
{
    // Copied on change so a sink that unregisters while an event is delivered does not disturb the loop.
    private static IAutomationEventSink[] _sinks = [];

    internal static bool HasSinks => _sinks.Length > 0;

    internal static void AddSink(IAutomationEventSink sink)
    {
        if (Array.IndexOf(_sinks, sink) < 0)
        {
            _sinks = [.. _sinks, sink];
        }
    }

    internal static void RemoveSink(IAutomationEventSink sink)
    {
        int index = Array.IndexOf(_sinks, sink);
        if (index >= 0)
        {
            var remaining = new IAutomationEventSink[_sinks.Length - 1];
            Array.Copy(_sinks, 0, remaining, 0, index);
            Array.Copy(_sinks, index + 1, remaining, index, _sinks.Length - index - 1);
            _sinks = remaining;
        }
    }

    internal static void RaisePropertyChanged(AutomationPeer peer, AutomationProperty property, object? oldValue, object? newValue)
    {
        foreach (var sink in _sinks)
        {
            sink.OnPropertyChanged(peer, property, oldValue, newValue);
        }
    }

    internal static void RaiseStructureChanged(AutomationPeer peer)
    {
        foreach (var sink in _sinks)
        {
            sink.OnStructureChanged(peer);
        }
    }

    internal static void RaiseFocusChanged(AutomationPeer peer)
    {
        foreach (var sink in _sinks)
        {
            sink.OnFocusChanged(peer);
        }
    }

    internal static void RaiseNotification(
        AutomationPeer peer,
        AutomationNotificationKind kind,
        AutomationNotificationProcessing processing,
        string text,
        string activityId)
    {
        foreach (var sink in _sinks)
        {
            sink.OnNotification(peer, kind, processing, text, activityId);
        }
    }

    internal static void RaiseEvent(AutomationPeer peer, AutomationEventKind kind)
    {
        foreach (var sink in _sinks)
        {
            sink.OnEvent(peer, kind);
        }
    }
}
