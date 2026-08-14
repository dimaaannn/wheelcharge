using System;

namespace WheelCharge.App.Charging
{
    /// <summary>
    /// Пределы живой ячейки Li-ion — по образцу <c>WheelTalk.Core/Battery/LiIonCell.cs</c>
    /// (приём скопирован, ссылки на проект нет: разные репозитории, слово владельца).
    /// </summary>
    public static class LiIonCell
    {
        /// <summary>Ниже ячейка не живёт — это уже не про напряжение пака.</summary>
        public const float MinVolts = 2.8f;

        /// <summary>Выше ячейка Li-ion не живёт — такой ряд физически невозможен.</summary>
        public const float MaxVolts = 4.25f;

        public static bool IsPlausible(float volts) => volts is >= MinVolts and <= MaxVolts;
    }

    /// <summary>
    /// Оценка процента заряда — чистая функция: числа на входе, число или ничего на выходе,
    /// никакого состояния. Прибор процент не сообщает — это наш расчёт, и он обязан вести
    /// себя честно на границах (см. <see cref="EstimatePercent"/>).
    /// </summary>
    /// <remarks>
    /// Правило владельца 13.08.2026 (`docs/APP-MAIN-PLAN.md`, шаг 1) — отменяет ту часть
    /// исходного ТЗ, что считала процент по залитым ампер-часам:
    /// <list type="number">
    /// <item><b>Основа — напряжение.</b> Измеренное (<c>HwscValues.OutputVoltage</c>) против
    /// уставки (<c>ConfigFields.OutputVoltage</c>) — уставка и есть «полный пак» по мнению
    /// владельца, мерить нужно относительно неё, не по абсолютным таблицам напряжений.</item>
    /// <item><b>Ток — второй, уточняющий признак.</b> У Li-ion зарядка идёт двумя фазами:
    /// сперва ток держится у уставки и растёт напряжение (CC), затем напряжение упирается в
    /// уставку и падает ток (CV). Упавший ток при напряжении у уставки — «почти полный».</item>
    /// <item><b>Ёмкость пакета</b> — задаёт пользователь, в проценте не участвует вовсе
    /// (годится только для отдельной надписи «залито X из ~Y Ач», не для этой функции).</item>
    /// </list>
    /// ⚠ <b>Капкан, ради которого второй признак и нужен: под током напряжение завышено.</b>
    /// На внутреннем сопротивлении пака падает тем больше, чем больше ток — измеренное
    /// напряжение во время заряда выше напряжения покоя. Взять голое отношение напряжения к
    /// уставке значит завышать заряд, причём сильнее всего в начале (там ток максимален).
    /// Поэтому вклад напряжения в оценку **дисконтируется током**: чем ток ближе к уставке
    /// (свежая CC-фаза), тем меньше веры голому напряжению; чем ток ближе к нулю (глубокая
    /// CV-фаза), тем меньше в измеренном напряжении паразитной добавки и тем больше веры ему.
    /// </remarks>
    public static class ChargeEstimator
    {
        /// <summary>Номинальное напряжение полностью заряженной ячейки Li-ion — тот же
        /// коэффициент, которым владелец сам делит уставку на число банок.</summary>
        public const float NominalCellVolts = 4.2f;

        /// <summary>
        /// Вес напряжения в смеси. Напряжение — основа (см. правило 1 в доке класса), поэтому
        /// вес больше половины; вторая доля — <see cref="CurrentTaperWeight"/>. Числа — решение
        /// разработчика, не физическая константа: разошлись бы с прибором — поправить здесь,
        /// не переписывая вызывающих.
        /// </summary>
        public const float VoltageWeight = 0.7f;

        /// <summary>Вес доли "ток утих" в смеси — см. <see cref="VoltageWeight"/>.</summary>
        public const float CurrentTaperWeight = 1f - VoltageWeight;

        /// <summary>
        /// Оценить процент заряда. Возвращает <c>null</c>, если оценить нечем или не по чему —
        /// **никогда не 0**: ноль на экране зарядника читается как «батарея пуста», это ложь о
        /// чужом железе (владелец). Причины пустого ответа:
        /// <list type="bullet">
        /// <item>любое из четырёх чисел не пришло (<c>null</c>) — нет данных;</item>
        /// <item>уставка напряжения ≤ 0 или уставка тока ≤ 0 — считать не от чего;</item>
        /// <item>число банок, выведенное из уставки (<c>уставка / 4.2</c>, округление),
        /// не даёт на банку правдоподобное Li-ion напряжение (<see cref="LiIonCell"/>) —
        /// **банки не считаются**, «полный пак» из уставки не восстановить;</item>
        /// <item>измеренное напряжение на банку тоже вне пределов <see cref="LiIonCell"/> —
        /// показание не про Li-ion-пак (шум, обрыв, нуль до первого кадра).</item>
        /// </list>
        /// Измеренное напряжение выше уставки — не ошибка (случается под током, тот самый
        /// капкан из доки класса): доля напряжения в смеси зажимается в [0..1], не отбрасывается.
        /// Измеренный ток 0 (заряд почти завершён либо выход выключен) — доля "ток утих"
        /// зажимается в 1, число всё равно возвращается.
        /// </summary>
        public static float? EstimatePercent(
            float? measuredVoltage, float? setpointVoltage,
            float? measuredCurrent, float? setpointCurrent)
        {
            if (measuredVoltage is not { } vMeasured || setpointVoltage is not { } vSetpoint ||
                measuredCurrent is not { } iMeasured || setpointCurrent is not { } iSetpoint)
                return null;   // нет данных

            if (float.IsNaN(vMeasured) || float.IsNaN(vSetpoint) || float.IsNaN(iMeasured) || float.IsNaN(iSetpoint))
                return null;   // испорченное значение с провода — не про заряд

            if (vSetpoint <= 0 || iSetpoint <= 0)
                return null;   // считать не от чего

            int cellCount = (int)MathF.Round(vSetpoint / NominalCellVolts);
            if (cellCount < 1)
                return null;   // банки не считаются

            float perCellSetpoint = vSetpoint / cellCount;
            float perCellMeasured = vMeasured / cellCount;
            if (!LiIonCell.IsPlausible(perCellSetpoint) || !LiIonCell.IsPlausible(perCellMeasured))
                return null;   // банки не считаются / измеренное не про Li-ion-пак

            float packMinVolts = cellCount * LiIonCell.MinVolts;
            float voltageDenominator = vSetpoint - packMinVolts;
            if (voltageDenominator <= 0)
                return null;   // защита от деления на ноль — при правдоподобных банках не случается

            float voltageFraction = Clamp01((vMeasured - packMinVolts) / voltageDenominator);
            float currentRatio = Clamp01(iMeasured / iSetpoint);
            float currentTaper = 1f - currentRatio;   // 0 — полный ток (CC), 1 — ток утих (CV/готово)

            float blended = VoltageWeight * voltageFraction + CurrentTaperWeight * currentTaper;
            return Clamp01(blended) * 100f;
        }

        private static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
    }
}
