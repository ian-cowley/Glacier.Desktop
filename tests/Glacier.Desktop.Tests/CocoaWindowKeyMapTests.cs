namespace Glacier.Desktop.Tests;

using Glacier.Desktop.Windowing.Platform.Mac;
using Xunit;

public sealed class CocoaWindowKeyMapTests
{
    [Theory]
    [InlineData((ushort)0x0D, 'W')]
    [InlineData((ushort)0x00, 'A')]
    [InlineData((ushort)0x01, 'S')]
    [InlineData((ushort)0x02, 'D')]
    [InlineData((ushort)0x0C, 'Q')]
    [InlineData((ushort)0x0E, 'E')]
    [InlineData((ushort)0x11, 'T')]
    [InlineData((ushort)0x05, 'G')]
    [InlineData((ushort)0x04, 'H')]
    [InlineData((ushort)0x1F, 'O')]
    [InlineData((ushort)0x23, 'P')]
    [InlineData((ushort)0x12, '1')]
    [InlineData((ushort)0x13, '2')]
    [InlineData((ushort)0x14, '3')]
    [InlineData((ushort)0x15, '4')]
    [InlineData((ushort)0x17, '5')]
    [InlineData((ushort)0x31, 0x20)] // VK_SPACE
    [InlineData((ushort)0x35, 0x1B)] // VK_ESCAPE
    [InlineData((ushort)0x24, 0x0D)] // VK_RETURN
    [InlineData((ushort)0x30, 0x09)] // VK_TAB
    [InlineData((ushort)0x33, 0x08)] // VK_BACK
    [InlineData((ushort)0x7B, 0x25)] // VK_LEFT
    [InlineData((ushort)0x7E, 0x26)] // VK_UP
    [InlineData((ushort)0x7C, 0x27)] // VK_RIGHT
    [InlineData((ushort)0x7D, 0x28)] // VK_DOWN
    [InlineData((ushort)0x38, 0x10)] // VK_SHIFT (Left)
    [InlineData((ushort)0x3C, 0x10)] // VK_SHIFT (Right)
    public void MapMacKeyCodeToVk_MapsCityViewerAndNavigationKeys(ushort macKeyCode, int expectedVk)
    {
        Assert.Equal(expectedVk, CocoaWindow.MapMacKeyCodeToVk(macKeyCode));
    }

    [Fact]
    public void MapMacKeyCodeToVk_ReturnsZeroForUnknownKey()
    {
        Assert.Equal(0, CocoaWindow.MapMacKeyCodeToVk(0xFFFF));
    }
}
