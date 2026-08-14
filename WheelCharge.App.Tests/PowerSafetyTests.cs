using WheelCharge.App.Charging;
using Xunit;

namespace WheelCharge.App.Tests;

/// <summary>
/// Правило «напряжение не меняют под нагрузкой» (владелец 14.08.2026). Тест здесь не ради
/// покрытия: ошибка в этой ветке означает запись напряжения на подключённый аккумулятор.
/// </summary>
public class PowerSafetyTests
{
    [Fact]
    public void ВыходВыключен_ГаситьНечего()
    {
        Assert.False(PowerSafety.MustPowerOffBeforeVoltage(151.2f, setpointVolts: 100.8f, outputOn: false));
    }

    [Fact]
    public void НапряжениеТоЖе_ПитаниеНеТрогаем()
    {
        Assert.False(PowerSafety.MustPowerOffBeforeVoltage(100.8f, setpointVolts: 100.8f, outputOn: true));
    }

    [Theory]
    [InlineData(100.83f)]   // в пределах допуска — то же самое напряжение
    [InlineData(100.77f)]
    public void РазницаВПределахДопуска_ЭтоТоЖеНапряжение(float requested)
    {
        Assert.False(PowerSafety.MustPowerOffBeforeVoltage(requested, setpointVolts: 100.8f, outputOn: true));
        Assert.False(PowerSafety.ChangesVoltage(requested, setpointVolts: 100.8f));
    }

    [Fact]
    public void НапряжениеДругое_ПодПитаниемТребуетГашения()
    {
        Assert.True(PowerSafety.MustPowerOffBeforeVoltage(151.2f, setpointVolts: 100.8f, outputOn: true));
        Assert.True(PowerSafety.ChangesVoltage(151.2f, setpointVolts: 100.8f));
    }

    [Fact]
    public void УставкаНеизвестна_ИдёмБезопаснымПутём()
    {
        // CONFIG ещё не пришёл: сравнивать не с чем, и «не знаю» трактуется как «отличается».
        Assert.True(PowerSafety.MustPowerOffBeforeVoltage(100.8f, setpointVolts: null, outputOn: true));
        Assert.True(PowerSafety.ChangesVoltage(100.8f, setpointVolts: null));
    }

    [Fact]
    public void СостояниеВыходаНеизвестно_СчитаемЧтоПодНагрузкой()
    {
        // Телеметрии ещё нет. Лишнее выключение стоит одного нажатия, лишняя запись под
        // нагрузкой — дороже.
        Assert.True(PowerSafety.MustPowerOffBeforeVoltage(151.2f, setpointVolts: 100.8f, outputOn: null));
    }

    [Fact]
    public void ВыходВыключен_ДажеПриНеизвестнойУставке_ГаситьНечего()
    {
        Assert.False(PowerSafety.MustPowerOffBeforeVoltage(151.2f, setpointVolts: null, outputOn: false));
    }
}
