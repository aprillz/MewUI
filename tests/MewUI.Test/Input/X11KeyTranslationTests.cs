using Aprillz.MewUI.Platform.Linux.X11;

namespace MewUI.Test.Input;

/// <summary>The text an X11 key press types when no input method supplies it.</summary>
[TestClass]
public sealed class X11KeyTranslationTests
{
    private const uint SHIFT = 1u << 0;
    private const uint CONTROL = 1u << 2;
    private const uint ALT = 1u << 3;
    private const uint ALT_GR = 1u << 7;

    [TestMethod]
    [DataRow(new byte[] { 0x61 }, 0x61L, 0u, "a")]
    [DataRow(new byte[] { 0x31 }, 0xFFB1L, 0u, "1")]
    [DataRow(new byte[] { 0x0D }, 0xFF0DL, 0u, "\r")]
    [DataRow(new byte[] { 0xE9 }, 0xE9L, 0u, "é")]
    [DataRow(new byte[] { 0xC9 }, 0xC9L, SHIFT, "É")]
    [DataRow(new byte[] { }, 0x010020ACL, ALT_GR, "€")]
    [DataRow(new byte[] { }, 0xFE51L, 0u, null)]
    [DataRow(new byte[] { }, 0xFFBEL, 0u, null)]
    public void APressTypesTheTextOfItsKeysym(byte[] lookup, long keysym, uint state, string? expected)
        => Assert.AreEqual(expected, X11KeyTranslation.TypedText(lookup, keysym, state));

    [TestMethod]
    [DataRow(CONTROL)]
    [DataRow(ALT)]
    public void ACommandPressTypesNoTextBeyondAscii(uint state)
        => Assert.IsNull(X11KeyTranslation.TypedText([0xE9], 0xE9, state));
}
