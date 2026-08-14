using WheelCharge.App.Charging;
using Xunit;

namespace WheelCharge.App.Tests;

/// <summary>
/// Замки на скопированные данные о пакетах (`docs/WHEEL-PACKS.md`). Проверяют не арифметику, а то,
/// что копия не расползлась: рядов одиннадцать, несуществующих среди них нет, и выбор ряда
/// не выдумывает того, чего не бывает.
/// </summary>
public class WheelPacksTests
{
    [Fact]
    public void Series_ElevenValues_AllEven()
    {
        Assert.Equal(11, WheelPacks.Series.Count);
        Assert.All(WheelPacks.Series, s => Assert.Equal(0, s % 2));
    }

    [Theory]
    [InlineData(22)] [InlineData(26)] [InlineData(28)] [InlineData(34)] [InlineData(38)]
    [InlineData(44)] [InlineData(46)] [InlineData(48)] [InlineData(52)] [InlineData(58)]
    public void Series_DoesNotContainRowsThatDoNotExist(int series)
        => Assert.False(WheelPacks.IsKnownSeries(series));

    [Theory]
    [InlineData(84f, 20)]        // Begode 84 В, KingSong 16X
    [InlineData(100.8f, 24)]     // Sherman, Falcon
    [InlineData(126f, 30)]       // Patton, S22
    [InlineData(134.4f, 32)]     // Master, V14
    [InlineData(151.2f, 36)]     // Sherman L, F18
    [InlineData(176.4f, 42)]     // Oryx, F22 Pro
    [InlineData(210f, 50)]       // Begode Race
    [InlineData(235.2f, 56)]     // InMotion P6
    [InlineData(252f, 60)]       // Begode X-Max
    public void NearestSeries_SpecVoltage_YieldsCatalogueRow(float volts, int expected)
        => Assert.Equal(expected, WheelPacks.NearestSeries(volts));

    [Fact]
    public void NearestSeries_VoltageOfARowThatDoesNotExist_SnapsToNearestExisting()
    {
        // 117,6 В — это ровно 28S, каких не бывает: берётся ближайший существующий.
        Assert.Equal(30, WheelPacks.NearestSeries(117.6f));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-10f)]
    [InlineData(5f)]      // ни один ряд не даёт живой банки
    [InlineData(1000f)]
    public void NearestSeries_NotAboutAPack_YieldsNothing(float volts)
        => Assert.Null(WheelPacks.NearestSeries(volts));

    [Fact]
    public void PossibleSeries_KeepsOnlyRowsWithLivingCells()
    {
        var possible = WheelPacks.PossibleSeries(126f);

        Assert.NotEmpty(possible);
        Assert.All(possible, s => Assert.True(LiIonCell.IsPlausible(126f / s)));
        Assert.All(possible, s => Assert.True(WheelPacks.IsKnownSeries(s)));
    }
}
