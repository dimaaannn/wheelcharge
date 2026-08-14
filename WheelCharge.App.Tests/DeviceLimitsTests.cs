using WheelCharge.App.Charging;
using Xunit;

namespace WheelCharge.App.Tests;

public class DeviceLimitsTests
{
    [Fact]
    public void ПределНеизвестен_НеПомечаем()
    {
        Assert.False(DeviceLimits.Exceeds(999f, null));
    }

    [Fact]
    public void ВПределах_НеПомечаем()
    {
        Assert.False(DeviceLimits.Exceeds(100.8f, 134.4f));
    }

    [Fact]
    public void РовноНаПределе_НеПомечаем()
    {
        Assert.False(DeviceLimits.Exceeds(134.4f, 134.4f));
    }

    [Fact]
    public void ВышеПредела_Помечаем()
    {
        Assert.True(DeviceLimits.Exceeds(151.2f, 134.4f));
    }
}
