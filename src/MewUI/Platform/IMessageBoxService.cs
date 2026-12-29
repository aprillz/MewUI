namespace Aprillz.MewUI.Platform;

/// <summary>
/// Platform implementation for message box dialogs.
/// </summary>
public interface IMessageBoxService
{
    /// <summary>Whether this platform can show a native message box.</summary>
    bool IsNativeDialogAvailable() => true;

    /// <summary>
    /// Shows a message box and returns true for OK or Yes, false for No, and for Cancel null beside a No button or
    /// false otherwise.
    /// </summary>
    bool? Show(nint owner, string text, string caption, NativeMessageBoxButtons buttons, NativeMessageBoxIcon icon);
}
