using System;
using System.Linq;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>
/// Каталог <see cref="ConfigFields"/> (docs/PROTOCOL.md §4, docs/FIELD-MAP-CONFIG.md). Замок, который
/// сам себя проверяет: каждая строка каталога прогоняется через разбор реального CONFIG —
/// ошибка в id/смещении/виде поля должна упасть тестом, а не всплыть у прибора.
/// </summary>
public class ConfigFieldsTests
{
    [Fact]
    public void All_MatchesRealConfigLayout_OffsetAndKindForEveryRow()
    {
        var cfg = HwscConfig.Parse(new byte[HwscConfig.WireLength]);

        foreach (var field in ConfigFields.All)
        {
            if (field.Kind == ConfigFieldKind.Str)
            {
                // строковые поля читаются не через ReadFrom(float) — это отдельный отказ,
                // проверенный в ConfigFieldTests; здесь важно, что это НЕ падение раскладки.
                Assert.Throws<NotSupportedException>(() => field.ReadFrom(cfg));
                continue;
            }

            var ex = Record.Exception(() => field.ReadFrom(cfg));
            Assert.True(ex is null,
                $"{field.Name} (id=0x{field.Id:x2}, offset={field.ConfigOffset}, kind={field.Kind}): {ex}");
        }
    }

    [Fact]
    public void All_HasThirtyFields()
    {
        Assert.Equal(30, ConfigFields.All.Count);
    }

    [Fact]
    public void All_NoDuplicateIds()
    {
        Assert.Equal(ConfigFields.All.Count, ConfigFields.All.Select(f => f.Id).Distinct().Count());
    }

    [Fact]
    public void All_NoDuplicateOffsets()
    {
        Assert.Equal(ConfigFields.All.Count, ConfigFields.All.Select(f => f.ConfigOffset).Distinct().Count());
    }

    [Theory]
    // шесть id вовсе без поля CONFIG (docs/FIELD-MAP-CONFIG.md табл.2 — "не найдено")
    [InlineData(0x18)] [InlineData(0x1D)] [InlineData(0x1F)]
    [InlineData(0x28)] [InlineData(0x2C)] [InlineData(0x2D)]
    // не CONFIG-поля вовсе: 0x0C — телеметрия VALUES, 0x13 — константа-очистка, 0x24 — reboot
    [InlineData(0x0C)] [InlineData(0x13)] [InlineData(0x24)]
    // три поля с известными id/смещением, но без имени (CONFIG №31–33) — не выдуманы
    [InlineData(0x2E)] [InlineData(0x2F)] [InlineData(0x30)]
    public void All_ExcludesUnknownAndNamelessIds(int id)
    {
        Assert.DoesNotContain(ConfigFields.All, f => f.Id == (byte)id);
    }

    [Fact]
    public void OutputVoltage_IsPresent_AndNotSensitive()
    {
        // ради неё всё затевалось — уставка выходного напряжения id=0x07, доступна и на виду
        Assert.Equal((byte)0x07, ConfigFields.OutputVoltage.Id);
        Assert.Equal(0, ConfigFields.OutputVoltage.ConfigOffset);
        Assert.Equal(ConfigFieldKind.F32, ConfigFields.OutputVoltage.Kind);
        Assert.False(ConfigFields.OutputVoltage.IsSensitive);
    }

    [Fact]
    public void CalibrationsAndMaxAndFactoryFields_AreMarkedSensitive()
    {
        var expected = new[]
        {
            ConfigFields.VoltageCalibration, ConfigFields.VoltageFeedbackCalibration,
            ConfigFields.CurrentCalibration, ConfigFields.CurrentFeedbackCalibration,
            ConfigFields.MaxVoltage, ConfigFields.MaxCurrentSingle,
            ConfigFields.FactoryParameters, ConfigFields.MaxPower,
        };

        foreach (var field in expected)
            Assert.True(field.IsSensitive, $"{field.Name} должен быть отмечен IsSensitive");

        // и ничего лишнего не помечено — иначе флаг обесценивается
        Assert.Equal(expected.Length, ConfigFields.All.Count(f => f.IsSensitive));
    }

    [Fact]
    public void OrdinarySetpoints_AreNotMarkedSensitive()
    {
        Assert.False(ConfigFields.OutputCurrent.IsSensitive);
        Assert.False(ConfigFields.OfflineVoltage.IsSensitive);
        Assert.False(ConfigFields.ShutdownCurrent.IsSensitive);
        Assert.False(ConfigFields.TempProtect.IsSensitive);
    }

    [Fact]
    public void StringFields_ArePresent_ButRefuseNumericWrite()
    {
        Assert.Equal((byte)0x1E, ConfigFields.BleName.Id);
        Assert.Equal((byte)0x2A, ConfigFields.DisplayLanguage.Id);

        Assert.Throws<NotSupportedException>(() => ConfigFields.BleName.SerializeValue(1f));
        Assert.Throws<NotSupportedException>(() => ConfigFields.DisplayLanguage.SerializeValue(1f));
    }

    [Fact]
    public void SerializeValue_String_OnStrField_EncodesAsUtf8()
    {
        var body = ConfigFields.BleName.SerializeValue("wheel");

        Assert.Equal(System.Text.Encoding.UTF8.GetBytes("wheel"), body);
    }

    [Fact]
    public void SerializeValue_String_OnNonStrField_Throws()
    {
        Assert.Throws<NotSupportedException>(() => ConfigFields.OutputVoltage.SerializeValue("72.5"));
    }

    // ------------------------------------------------------------ общий/служебный API (docs/API-SPLIT.md)

    /// <summary>id ровно двенадцати полей каталога общего API — числами, не на слово
    /// (docs/API-SPLIT.md «Итог: что куда»; id 0x0C — отдельная операция SetOutputAsync,
    /// не поле CONFIG, в каталоге не участвует, но входит в «13 ручек» владельца).</summary>
    private static readonly byte[] GeneralIds =
        { 0x07, 0x08, 0x0B, 0x14, 0x15, 0x1E, 0x20, 0x21, 0x22, 0x23, 0x26, 0x27 };

    [Fact]
    public void General_HasExactlyTwelveConfigFields_WithGivenIds()
    {
        var general = ConfigFields.All.Where(f => f.Tier == ConfigFieldTier.General).ToList();

        Assert.Equal(12, general.Count);
        Assert.Equal(GeneralIds.OrderBy(x => x), general.Select(f => f.Id).OrderBy(x => x));
    }

    [Fact]
    public void Service_IsEverythingElse_EighteenFields()
    {
        // Итого в каталоге 30: 12 общих + 18 служебных. Владелец в сообщении насчитал
        // "17" словом — пересчитано числами по перечисленным именам/id и вышло 18
        // (совпадает и с 30-12=18, и с построчным перечнем из docs/API-SPLIT.md); расхождение
        // с "17" — арифметика в сообщении, не состав списка, названный поимённо.
        var service = ConfigFields.All.Where(f => f.Tier == ConfigFieldTier.Service).ToList();

        Assert.Equal(18, service.Count);
        Assert.Equal(ConfigFields.All.Count - GeneralIds.Length, service.Count);
        Assert.DoesNotContain(service, f => GeneralIds.Contains(f.Id));
    }

    [Fact]
    public void ButtonControl_IsGeneral_NotService()
    {
        // 0x23 — конкретно то поле, ради которого разделение и уточнялось в этом же заходе.
        Assert.Equal(ConfigFieldTier.General, ConfigFields.ButtonControl.Tier);
    }

    [Fact]
    public void UnmarkedField_DefaultsToServiceTier()
    {
        // защита от будущей ошибки: новое поле без явного Tier должно быть недоступно из
        // общего API по умолчанию, а не наоборот.
        Assert.Equal(ConfigFieldTier.Service, ConfigFields.TempProtect.Tier);
    }
}
