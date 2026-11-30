namespace Aprillz.MewUI.Automation;

/// <summary>How a reader announces a change of an element the user is not at.</summary>
public enum AutomationLiveSetting
{
    /// <summary>The change is not announced.</summary>
    Off,
    /// <summary>The change is announced when the reader is idle.</summary>
    Polite,
    /// <summary>The change is announced at once, interrupting the reader.</summary>
    Assertive
}

/// <summary>The level of a heading, which readers navigate by.</summary>
public enum AutomationHeadingLevel
{
    /// <summary>The element is not a heading.</summary>
    None,
    Level1,
    Level2,
    Level3,
    Level4,
    Level5,
    Level6,
    Level7,
    Level8,
    Level9
}

/// <summary>What a notification raised by <see cref="AutomationPeer.RaiseNotification"/> is about.</summary>
public enum AutomationNotificationKind
{
    /// <summary>Something was added.</summary>
    ItemAdded,
    /// <summary>Something was removed.</summary>
    ItemRemoved,
    /// <summary>An action completed.</summary>
    ActionCompleted,
    /// <summary>An action was aborted.</summary>
    ActionAborted,
    /// <summary>Anything else.</summary>
    Other
}

/// <summary>The order a reader speaks notifications in.</summary>
public enum AutomationNotificationProcessing
{
    /// <summary>Spoken at once, along with every other notification.</summary>
    ImportantAll,
    /// <summary>Spoken at once; only the latest with the same activity is kept.</summary>
    ImportantMostRecent,
    /// <summary>Spoken when the reader is idle, along with every other notification.</summary>
    All,
    /// <summary>Spoken when the reader is idle; only the latest with the same activity is kept.</summary>
    MostRecent,
    /// <summary>Spoken when the reader is idle; the one being spoken finishes and only the latest after it is kept.</summary>
    CurrentThenMostRecent
}
