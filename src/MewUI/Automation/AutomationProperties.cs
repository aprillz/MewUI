using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Automation;

/// <summary>Attached properties that describe an element to assistive technology and automation clients.</summary>
public static class AutomationProperties
{
    /// <summary>The name a reader announces for the element, used before any name the control derives itself.</summary>
    public static readonly MewProperty<string> NameProperty =
        MewProperty<string>.Register<UIElement>("AutomationProperties.Name", string.Empty);

    /// <summary>A stable identifier automation clients find the element by; it is not announced.</summary>
    public static readonly MewProperty<string> AutomationIdProperty =
        MewProperty<string>.Register<UIElement>("AutomationProperties.AutomationId", string.Empty);

    /// <summary>Extra guidance a reader can announce after the name.</summary>
    public static readonly MewProperty<string> HelpTextProperty =
        MewProperty<string>.Register<UIElement>("AutomationProperties.HelpText", string.Empty);

    /// <summary>An element whose text names this one, such as a label beside an edit box.</summary>
    public static readonly MewProperty<UIElement?> LabeledByProperty =
        MewProperty<UIElement?>.Register<UIElement>("AutomationProperties.LabeledBy", null);

    /// <summary>Which views of the automation tree the element appears in.</summary>
    public static readonly MewProperty<AccessibilityView> AccessibilityViewProperty =
        MewProperty<AccessibilityView>.Register<UIElement>("AutomationProperties.AccessibilityView", AccessibilityView.Control);

    /// <summary>How a change of the element's text is announced while the user is elsewhere; the default is off.</summary>
    public static readonly MewProperty<AutomationLiveSetting> LiveSettingProperty =
        MewProperty<AutomationLiveSetting>.Register<UIElement>("AutomationProperties.LiveSetting", AutomationLiveSetting.Off);

    /// <summary>A short state of the element, such as "busy" or "3 errors", announced after its value.</summary>
    public static readonly MewProperty<string> ItemStatusProperty =
        MewProperty<string>.Register<UIElement>("AutomationProperties.ItemStatus", string.Empty);

    /// <summary>The position among the items of a set, counted from 1; the default, -1, leaves it unknown.</summary>
    public static readonly MewProperty<int> PositionInSetProperty =
        MewProperty<int>.Register<UIElement>("AutomationProperties.PositionInSet", -1);

    /// <summary>The number of items in the set the element belongs to; the default, -1, leaves it unknown.</summary>
    public static readonly MewProperty<int> SizeOfSetProperty =
        MewProperty<int>.Register<UIElement>("AutomationProperties.SizeOfSet", -1);

    /// <summary>The heading level readers navigate by; the default is no heading.</summary>
    public static readonly MewProperty<AutomationHeadingLevel> HeadingLevelProperty =
        MewProperty<AutomationHeadingLevel>.Register<UIElement>("AutomationProperties.HeadingLevel", AutomationHeadingLevel.None);

    /// <summary>Whether a form cannot be completed without the element's value.</summary>
    public static readonly MewProperty<bool> IsRequiredForFormProperty =
        MewProperty<bool>.Register<UIElement>("AutomationProperties.IsRequiredForForm", false);

    /// <summary>The control type in the user's language, announced in place of the standard one.</summary>
    public static readonly MewProperty<string> LocalizedControlTypeProperty =
        MewProperty<string>.Register<UIElement>("AutomationProperties.LocalizedControlType", string.Empty);

    public static string GetName(UIElement element) => element.GetAttachedValue(NameProperty);

    public static void SetName(UIElement element, string value) => element.SetAttachedValue(NameProperty, value ?? string.Empty);

    public static string GetAutomationId(UIElement element) => element.GetAttachedValue(AutomationIdProperty);

    public static void SetAutomationId(UIElement element, string value) => element.SetAttachedValue(AutomationIdProperty, value ?? string.Empty);

    public static string GetHelpText(UIElement element) => element.GetAttachedValue(HelpTextProperty);

    public static void SetHelpText(UIElement element, string value) => element.SetAttachedValue(HelpTextProperty, value ?? string.Empty);

    public static UIElement? GetLabeledBy(UIElement element) => element.GetAttachedValue(LabeledByProperty);

    public static void SetLabeledBy(UIElement element, UIElement? value) => element.SetAttachedValue(LabeledByProperty, value);

    public static AutomationLiveSetting GetLiveSetting(UIElement element) => element.GetAttachedValue(LiveSettingProperty);

    public static void SetLiveSetting(UIElement element, AutomationLiveSetting value) => element.SetAttachedValue(LiveSettingProperty, value);

    public static string GetItemStatus(UIElement element) => element.GetAttachedValue(ItemStatusProperty);

    public static void SetItemStatus(UIElement element, string value) => element.SetAttachedValue(ItemStatusProperty, value ?? string.Empty);

    public static int GetPositionInSet(UIElement element) => element.GetAttachedValue(PositionInSetProperty);

    public static void SetPositionInSet(UIElement element, int value) => element.SetAttachedValue(PositionInSetProperty, value);

    public static int GetSizeOfSet(UIElement element) => element.GetAttachedValue(SizeOfSetProperty);

    public static void SetSizeOfSet(UIElement element, int value) => element.SetAttachedValue(SizeOfSetProperty, value);

    public static AutomationHeadingLevel GetHeadingLevel(UIElement element) => element.GetAttachedValue(HeadingLevelProperty);

    public static void SetHeadingLevel(UIElement element, AutomationHeadingLevel value) => element.SetAttachedValue(HeadingLevelProperty, value);

    public static bool GetIsRequiredForForm(UIElement element) => element.GetAttachedValue(IsRequiredForFormProperty);

    public static void SetIsRequiredForForm(UIElement element, bool value) => element.SetAttachedValue(IsRequiredForFormProperty, value);

    public static string GetLocalizedControlType(UIElement element) => element.GetAttachedValue(LocalizedControlTypeProperty);

    public static void SetLocalizedControlType(UIElement element, string value) => element.SetAttachedValue(LocalizedControlTypeProperty, value ?? string.Empty);

    public static AccessibilityView GetAccessibilityView(UIElement element) => element.GetAttachedValue(AccessibilityViewProperty);

    public static void SetAccessibilityView(UIElement element, AccessibilityView value) => element.SetAttachedValue(AccessibilityViewProperty, value);
}
