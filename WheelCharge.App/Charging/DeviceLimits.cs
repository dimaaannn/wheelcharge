namespace WheelCharge.App.Charging
{
    /// <summary>
    /// Пометка «похоже, прибор это не примет» — не запрет (решение владельца 14.08.2026, отменяет
    /// более раннюю версию правила, где превышение обрывало запись). Слово о том, что реально
    /// принято, — у самого прибора (<c>WriteResult.Acked</c>); эта функция только красит поле
    /// раньше, чем дойдёт до записи.
    /// <para>
    /// Предел берём <b>только</b> от прибора (CONFIG: <c>MaxVoltage</c>, <c>MaxCurrentSingle</c>) —
    /// приборов много, диапазоны у них разные, и свой предел был бы выдумкой. Предел неизвестен
    /// (CONFIG ещё не пришёл) — не помечаем вовсе, а не подставляем что-то своё.
    /// </para>
    /// </summary>
    public static class DeviceLimits
    {
        public static bool Exceeds(float requested, float? limit) => limit is { } max && requested > max;
    }
}
