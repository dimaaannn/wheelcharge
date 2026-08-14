using System;

namespace WheelCharge.App.Charging
{
    /// <summary>
    /// Одна точка графика зарядки — то, что фактически нужно трём кривым ТЗ (ток, мощность,
    /// заряд), не весь <c>HwscValues</c> целиком: буфер держит 48 точек, и лишние поля в
    /// каждой — лишняя память без пользы.
    /// </summary>
    /// <param name="Timestamp">Момент опроса — для подписи времени сессии, не для оси X
    /// графика (та размечена по индексу точки, ТЗ §7: окно ≈48 c при точке в секунду).</param>
    /// <param name="Current">Измеренный ток, А (<c>HwscValues.OutputCurrent</c>).</param>
    /// <param name="Power">Измеренная мощность, Вт (<c>HwscValues.OutputPower</c> — уже
    /// вычислена в библиотеке, сюда приходит готовой, не пересчитывается здесь).</param>
    /// <param name="ChargePercent">Оценка заряда на этот момент — <see langword="null"/>,
    /// если <see cref="ChargeEstimator.EstimatePercent"/> не смог посчитать (см. там).</param>
    public readonly record struct ChartPoint(DateTimeOffset Timestamp, float Current, float Power, float? ChargePercent);
}
