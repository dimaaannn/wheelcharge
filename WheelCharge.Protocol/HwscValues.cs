using System;
using System.Collections.Generic;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Телеметрия VALUES (тело ответа CMD 0x06 → 0x0C, docs/PROTOCOL.md §5). Раскладка типов и
    /// смещений — закон, не менять. Имена и единицы измерения — из разбора родного приложения
    /// (Dart AOT, экран телеметрии); доказательства по строкам main.dart — docs/FIELD-MAP-VALUES.md.
    /// Значения — сырой float, без округления.
    /// </summary>
    public sealed record HwscValues(
        float InputVoltage, float InputCurrent, float InputFrequency,
        float Temperature, float Temperature1,
        float OutputVoltage, float OutputCurrent,
        float CurrentControlPercent, float Efficiency,
        bool OutputOn,
        float ChargedAmpHours, float ChargedWattHours,
        byte ModuleCount)
    {
        /// <summary>Точная длина тела VALUES в байтах (docs/PROTOCOL.md §5).</summary>
        public const int WireLength = 46;

        /// <summary>
        /// Входная мощность, Вт. Прибор её не шлёт отдельным полем — родное приложение
        /// считает так же, произведением InputVoltage×InputCurrent (main.dart:28035–28073).
        /// </summary>
        public float InputPower => InputVoltage * InputCurrent;

        /// <summary>
        /// Выходная мощность, Вт. Прибор её не шлёт отдельным полем — родное приложение
        /// считает так же, произведением OutputVoltage×OutputCurrent (main.dart:28165–28209).
        /// </summary>
        public float OutputPower => OutputVoltage * OutputCurrent;

        public static HwscValues Parse(byte[] payload)
        {
            if (payload is null) throw new ArgumentNullException(nameof(payload));
            if (payload.Length != WireLength)
                throw new ArgumentException($"VALUES: ожидалось {WireLength} байт, получено {payload.Length}", nameof(payload));

            return new HwscValues(
                InputVoltage: FrameCodec.ReadF32LE(payload, 0),
                InputCurrent: FrameCodec.ReadF32LE(payload, 4),
                InputFrequency: FrameCodec.ReadF32LE(payload, 8),
                Temperature: FrameCodec.ReadF32LE(payload, 12),
                Temperature1: FrameCodec.ReadF32LE(payload, 16),
                OutputVoltage: FrameCodec.ReadF32LE(payload, 20),
                OutputCurrent: FrameCodec.ReadF32LE(payload, 24),
                CurrentControlPercent: FrameCodec.ReadF32LE(payload, 28),
                Efficiency: FrameCodec.ReadF32LE(payload, 32),
                // ⚠ ОТ ПРОТИВНОГО, живой захват (владелец сверил с родным приложением):
                // байт 0x01 на этом смещении пришёл в момент, когда выход был подтверждённо
                // ВЫКЛЮЧЕН — то есть 1 = разомкнут (выключено), 0 = замкнут (включено).
                // Прежнее "payload[36] == 1" читало байт наоборот. Имя свойства осталось
                // честным ("правда ли выход включён") — инверсия спрятана только здесь.
                OutputOn: payload[36] == 0,
                ChargedAmpHours: FrameCodec.ReadF32LE(payload, 37),
                ChargedWattHours: FrameCodec.ReadF32LE(payload, 41),
                ModuleCount: payload[45]);
        }

        /// <summary>Плоский список полей для вывода/UI (имена, смещения, единицы — docs/PROTOCOL.md §5).</summary>
        public IReadOnlyList<Field> ToFields() => new List<Field>
        {
            new("InputVoltage", 0, "f32", InputVoltage, "В"),
            new("InputCurrent", 4, "f32", InputCurrent, "А"),
            new("InputFrequency", 8, "f32", InputFrequency, "Гц"),
            new("Temperature", 12, "f32", Temperature, "°C"),
            new("Temperature1", 16, "f32", Temperature1, "°C"),
            new("OutputVoltage", 20, "f32", OutputVoltage, "В"),
            new("OutputCurrent", 24, "f32", OutputCurrent, "А"),
            new("CurrentControlPercent", 28, "f32", CurrentControlPercent, "%"),
            new("Efficiency", 32, "f32", Efficiency, "%"),
            new("OutputOn", 36, "u8", OutputOn),
            new("ChargedAmpHours", 37, "f32", ChargedAmpHours, "Ач"),
            new("ChargedWattHours", 41, "f32", ChargedWattHours, "Втч"),
            new("ModuleCount", 45, "u8", ModuleCount),
        };
    }
}
