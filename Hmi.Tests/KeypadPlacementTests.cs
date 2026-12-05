using Hmi.Core;
using Hmi.Runtime.Views.Controls;

namespace Hmi.Tests;

public class KeypadPlacementTests
{
    private static readonly SizeD Host = new(1024, 768);
    private static readonly SizeD Keypad = new(300, 388);

    [Fact]
    public void Place_PrefersBelow_WhenEnoughRoom()
    {
        var p = KeypadPlacement.Place(new RectD(100, 100, 120, 40), Keypad, Host);

        Assert.Equal(100, p.X, 3);
        Assert.Equal(144, p.Y, 3); // 100 + 40 + 4
    }

    [Fact]
    public void Place_FlipsAbove_WhenBelowOverflows()
    {
        var p = KeypadPlacement.Place(new RectD(100, 400, 120, 40), Keypad, Host);

        Assert.Equal(100, p.X, 3);
        Assert.Equal(8, p.Y, 3); // 400 - 388 - 4 = 8
    }

    [Fact]
    public void Place_SticksToBottom_WhenNeitherSideFits()
    {
        var host = new SizeD(1024, 500);
        var p = KeypadPlacement.Place(new RectD(100, 40, 120, 450), Keypad, host);

        Assert.Equal(104, p.Y, 3); // 500 - 388 - 8；若跳过"贴底"会被夹到 8
    }

    [Fact]
    public void Place_ClampsRight_WhenOwnerNearRightEdge()
    {
        var p = KeypadPlacement.Place(new RectD(900, 100, 200, 40), Keypad, Host);

        Assert.Equal(716, p.X, 3); // 1024 - 300 - 8
    }

    [Fact]
    public void Place_ClampsLeft_WhenOwnerHasNegativeX()
    {
        var p = KeypadPlacement.Place(new RectD(-50, 100, 100, 40), Keypad, Host);

        Assert.Equal(8, p.X, 3);
    }

    [Fact]
    public void Place_ClampsTopLeft_WhenHostSmallerThanKeypad()
    {
        var p = KeypadPlacement.Place(new RectD(10, 10, 50, 20), Keypad, new SizeD(200, 200));

        Assert.Equal(8, p.X, 3);
        Assert.Equal(8, p.Y, 3);
    }

    [Fact]
    public void Place_KeepsOwnerLeft_WhenFits()
    {
        var p = KeypadPlacement.Place(new RectD(50, 300, 100, 40), Keypad, new SizeD(800, 800));

        Assert.Equal(50, p.X, 3);
        Assert.Equal(344, p.Y, 3);
    }
}
