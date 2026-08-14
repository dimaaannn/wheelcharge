using WheelCharge.App.Charging;
using Xunit;

namespace WheelCharge.App.Tests;

/// <summary>
/// Замки на каталог шаблонов колёс (`WheelTemplates.cs`, данные — из `docs/WHEEL-PACKS.md`): каждая
/// строка согласована сама с собой и с известными рядами, список для выпадающего меню без
/// повторов и пустых строк.
/// </summary>
public class WheelTemplatesTests
{
    [Fact]
    public void FullVolts_MatchesSeriesTimesCellVoltage()
    {
        foreach (var t in WheelTemplates.All)
            Assert.True(Math.Abs(t.FullVolts - t.Series * 4.2f) < 0.05f, $"{t.Brand} {t.Model}: {t.FullVolts} В против {t.Series}S");
    }

    [Fact]
    public void Series_AreAllKnown()
    {
        foreach (var t in WheelTemplates.All)
            Assert.True(WheelPacks.IsKnownSeries(t.Series), $"{t.Brand} {t.Model}: ряд {t.Series} не значится в WheelPacks");
    }

    [Fact]
    public void DisplayNames_AreUniqueAndNotEmpty()
    {
        var names = WheelTemplates.DisplayNames();

        Assert.Equal(WheelTemplates.All.Count, names.Count);
        Assert.All(names, n => Assert.False(string.IsNullOrWhiteSpace(n)));
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void PresetName_IsBrandAndModelWithoutVoltage()
    {
        var template = WheelTemplates.All[0];
        Assert.Equal($"{template.Brand} {template.Model}", WheelTemplates.PresetName(template));
    }
}
