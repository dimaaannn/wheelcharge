using WheelCharge.App.Charging;
using Xunit;

namespace WheelCharge.App.Tests;

/// <summary>
/// Оценка заряда — чистая функция, правило владельца 13.08.2026 (`docs/APP-MAIN-PLAN.md` шаг 1):
/// основа — напряжение против уставки, ток второй признак (дисконтирует завышение под
/// нагрузкой), ёмкость пакета в проценте не участвует. Замки — на границы, не на число само
/// по себе: «нет данных», «ток нулевой», «напряжение выше уставки», «банки не считаются».
/// </summary>
public class ChargeEstimatorTests
{
    // Уставка 84.0 В = ровно 20 банок × 4.2 В — круглые числа для проверки руками.
    // packMin = 20×2.8 = 56.0 В, диапазон напряжения 56.0..84.0 (28.0 В).
    private const float Setpoint = 84.0f;
    private const float SetpointCurrent = 5.0f;

    // ------------------------------------------------------------ нет данных → null, не 0

    [Theory]
    [InlineData(null, 84f, 5f, 5f)]
    [InlineData(70f, null, 5f, 5f)]
    [InlineData(70f, 84f, null, 5f)]
    [InlineData(70f, 84f, 5f, null)]
    [InlineData(null, null, null, null)]
    public void EstimatePercent_AnyValueMissing_ReturnsNull(float? v, float? vSet, float? i, float? iSet)
    {
        Assert.Null(ChargeEstimator.EstimatePercent(v, vSet, i, iSet));
    }

    // ------------------------------------------------------------ считать не от чего

    [Fact]
    public void EstimatePercent_SetpointVoltageZeroOrNegative_ReturnsNull()
    {
        Assert.Null(ChargeEstimator.EstimatePercent(70f, 0f, 2f, SetpointCurrent));
        Assert.Null(ChargeEstimator.EstimatePercent(70f, -1f, 2f, SetpointCurrent));
    }

    [Fact]
    public void EstimatePercent_SetpointCurrentZeroOrNegative_ReturnsNull()
    {
        Assert.Null(ChargeEstimator.EstimatePercent(70f, Setpoint, 2f, 0f));
        Assert.Null(ChargeEstimator.EstimatePercent(70f, Setpoint, 2f, -1f));
    }

    // ------------------------------------------------------------ банки не считаются

    [Fact]
    public void EstimatePercent_SetpointTooLowForOneCell_BanksDontCount_ReturnsNull()
    {
        // 2.5 В на "уставку" даёт 1 банку (round(2.5/4.2)), а 2.5 В/банка ниже LiIonCell.MinVolts
        // (2.8) — не физическая уставка Li-ion, оценивать не от чего.
        Assert.Null(ChargeEstimator.EstimatePercent(2.5f, 2.5f, 1f, 1f));
    }

    [Fact]
    public void EstimatePercent_MeasuredVoltageWildlyImplausible_BanksDontCount_ReturnsNull()
    {
        // 90.0 В на 20 банок = 4.5 В/банка — выше LiIonCell.MaxVolts (4.25), физически
        // невозможно для живой ячейки: показание не про этот пак (шум/обрыв), не оценка.
        Assert.Null(ChargeEstimator.EstimatePercent(90f, Setpoint, SetpointCurrent, SetpointCurrent));
    }

    // ------------------------------------------------------------ напряжение выше уставки — не ошибка

    [Fact]
    public void EstimatePercent_MeasuredSlightlyAboveSetpoint_ClampsInsteadOfFailing()
    {
        // 85.0 В на 20 банок = 4.25 В/банка — ровно на границе LiIonCell.MaxVolts, ещё
        // правдоподобно (IR-просадка под нагрузкой поднимает измеренное выше уставки).
        var percent = ChargeEstimator.EstimatePercent(85f, Setpoint, SetpointCurrent, SetpointCurrent);

        Assert.NotNull(percent);
        Assert.InRange(percent!.Value, 0f, 100f);
    }

    // ------------------------------------------------------------ ток нулевой — не ошибка

    [Fact]
    public void EstimatePercent_ZeroMeasuredCurrent_StillReturnsValue()
    {
        // Ток утих полностью (конец CV-фазы или выход выключен) — не деление на ноль,
        // не null: доля "ток утих" просто зажимается в 1.
        var percent = ChargeEstimator.EstimatePercent(70f, Setpoint, 0f, SetpointCurrent);

        Assert.NotNull(percent);
        Assert.InRange(percent!.Value, 0f, 100f);
    }

    [Fact]
    public void EstimatePercent_VoltageAtSetpoint_ZeroCurrent_IsFullyCharged()
    {
        // Напряжение точно у уставки, ток утих целиком — оба признака согласны: почти полный.
        var percent = ChargeEstimator.EstimatePercent(Setpoint, Setpoint, 0f, SetpointCurrent);

        Assert.Equal(100f, percent!.Value, precision: 3);
    }

    [Fact]
    public void EstimatePercent_VoltageAtPackMinimum_FullCurrent_IsNearEmpty()
    {
        // Напряжение на нижней границе банок, ток на полной уставке (свежая CC-фаза) —
        // оба признака согласны: почти пусто. Легитимный вычисленный 0, не скрытое "нет данных".
        float packMin = 20 * WheelCharge.App.Charging.LiIonCell.MinVolts;   // 56.0
        var percent = ChargeEstimator.EstimatePercent(packMin, Setpoint, SetpointCurrent, SetpointCurrent);

        Assert.Equal(0f, percent!.Value, precision: 3);
    }

    // ------------------------------------------------------------ капкан: под током напряжение завышено

    [Fact]
    public void EstimatePercent_SameVoltage_LowerCurrent_GivesHigherEstimate()
    {
        // Ровно то самое: одно и то же измеренное напряжение, но разный ток. Владелец —
        // "под током напряжение завышено, посчитать в лоб значит завысить заряд". Значит при
        // прочих равных меньший ток (ближе к CV, к настоящему покою) обязан давать оценку
        // не ниже, чем полный ток (свежая CC-фаза, максимальная паразитная просадка).
        const float measuredVoltage = 60f;   // 4/28 = ~14% по голому напряжению

        var atFullCurrent = ChargeEstimator.EstimatePercent(measuredVoltage, Setpoint, SetpointCurrent, SetpointCurrent);
        var atTaperedCurrent = ChargeEstimator.EstimatePercent(measuredVoltage, Setpoint, 0.5f, SetpointCurrent);

        Assert.NotNull(atFullCurrent);
        Assert.NotNull(atTaperedCurrent);
        Assert.True(atTaperedCurrent!.Value > atFullCurrent!.Value,
            $"утихший ток должен давать оценку выше полного при том же напряжении: {atTaperedCurrent} <= {atFullCurrent}");
    }

    [Fact]
    public void EstimatePercent_WeightsSumToOne()
    {
        // Регрессия на смысл констант: доли смеси не должны разъехаться в сумме.
        Assert.Equal(1f, ChargeEstimator.VoltageWeight + ChargeEstimator.CurrentTaperWeight, precision: 5);
    }

    [Fact]
    public void EstimatePercent_ResultAlwaysWithinBounds()
    {
        // Даже на некруглых числах результат — легальный процент, не мусор за пределами 0..100.
        var percent = ChargeEstimator.EstimatePercent(71.3f, 82.4f, 3.7f, 6.1f);

        Assert.NotNull(percent);
        Assert.InRange(percent!.Value, 0f, 100f);
    }
}
