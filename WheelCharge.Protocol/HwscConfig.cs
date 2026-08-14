using System;
using System.Collections.Generic;
using System.Text;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// CONFIG (тело ответа CMD 0x05 → 0x0A, docs/PROTOCOL.md §4). Раскладка типов и смещений —
    /// закон, не менять. Имена полей — нейтральные номера по позиции в таблице §4: семантика
    /// (какая уставка/калибровка) не подтверждена живым захватом. Значения — сырой float,
    /// без округления. Строки — сырые байты фиксированной длины плюс свойство с NUL-обрезкой.
    /// </summary>
    public sealed record HwscConfig(
        float F1, float F2, float F3, float F4,
        byte U5,
        float F6, float F7, float F8, float F9, float F10, float F11,
        byte U12,
        float F13,
        byte U14, byte U15, byte U16, byte U17, byte U18, byte U19,
        byte[] S20Raw,
        byte U21,
        float F22, float F23,
        byte U24, byte U25, byte U26,
        ushort U27, ushort U28,
        byte[] S29Raw,
        byte U30, byte U31, byte U32, byte U33)
    {
        /// <summary>Полная длина тела CONFIG (docs/PROTOCOL.md §4) — все 33 поля.</summary>
        public const int WireLength = 103;

        /// <summary>
        /// Короткий вариант тела, встреченный у живого прибора 13.08.2026 (прошивка `tps_2.0.1`):
        /// **101 байт** — те же поля, но без двух последних однобайтовых (№32 @101, №33 @102).
        /// Показательно, что это ровно те поля, которым разбор родного приложения не нашёл ни
        /// метки, ни имени: их у этой прошивки попросту нет. Всё, что до них, совпало байт в байт
        /// (уставка 134,0 В и 5,0 А на своих местах).
        /// </summary>
        public const int ShortWireLength = 101;

        private const int S20Length = 23;
        private const int S29Length = 8;

        /// <summary>Поле 20 (str23 @52), обрезанное по первому NUL-байту.</summary>
        public string S20 => TrimNul(S20Raw);

        /// <summary>Поле 29 (str8 @91), обрезанное по первому NUL-байту.</summary>
        public string S29 => TrimNul(S29Raw);

        public static HwscConfig Parse(byte[] payload)
        {
            if (payload is null) throw new ArgumentNullException(nameof(payload));
            if (payload.Length != WireLength && payload.Length != ShortWireLength)
                throw new ArgumentException(
                    $"CONFIG: ожидалось {ShortWireLength} или {WireLength} байт, получено {payload.Length}", nameof(payload));

            // Два последних байта есть не у всякой прошивки — см. ShortWireLength.
            bool hasTail = payload.Length == WireLength;

            return new HwscConfig(
                F1: FrameCodec.ReadF32LE(payload, 0),
                F2: FrameCodec.ReadF32LE(payload, 4),
                F3: FrameCodec.ReadF32LE(payload, 8),
                F4: FrameCodec.ReadF32LE(payload, 12),
                U5: payload[16],
                F6: FrameCodec.ReadF32LE(payload, 17),
                F7: FrameCodec.ReadF32LE(payload, 21),
                F8: FrameCodec.ReadF32LE(payload, 25),
                F9: FrameCodec.ReadF32LE(payload, 29),
                F10: FrameCodec.ReadF32LE(payload, 33),
                F11: FrameCodec.ReadF32LE(payload, 37),
                U12: payload[41],
                F13: FrameCodec.ReadF32LE(payload, 42),
                U14: payload[46], U15: payload[47], U16: payload[48],
                U17: payload[49], U18: payload[50], U19: payload[51],
                S20Raw: Slice(payload, 52, S20Length),
                U21: payload[75],
                F22: FrameCodec.ReadF32LE(payload, 76),
                F23: FrameCodec.ReadF32LE(payload, 80),
                U24: payload[84], U25: payload[85], U26: payload[86],
                U27: FrameCodec.ReadU16LE(payload, 87),
                U28: FrameCodec.ReadU16LE(payload, 89),
                S29Raw: Slice(payload, 91, S29Length),
                U30: payload[99], U31: payload[100],
                U32: hasTail ? payload[101] : (byte)0,
                U33: hasTail ? payload[102] : (byte)0);
        }

        private static byte[] Slice(byte[] src, int offset, int length)
        {
            var dst = new byte[length];
            Array.Copy(src, offset, dst, 0, length);
            return dst;
        }

        private static string TrimNul(byte[] raw)
        {
            int len = Array.IndexOf(raw, (byte)0);
            return Encoding.UTF8.GetString(raw, 0, len < 0 ? raw.Length : len);
        }

        /// <summary>Плоский список полей для вывода/UI (имена, смещения — docs/PROTOCOL.md §4).</summary>
        public IReadOnlyList<Field> ToFields() => new List<Field>
        {
            new("F1", 0, "f32", F1), new("F2", 4, "f32", F2), new("F3", 8, "f32", F3), new("F4", 12, "f32", F4),
            new("U5", 16, "u8", U5),
            new("F6", 17, "f32", F6), new("F7", 21, "f32", F7), new("F8", 25, "f32", F8),
            new("F9", 29, "f32", F9), new("F10", 33, "f32", F10), new("F11", 37, "f32", F11),
            new("U12", 41, "u8", U12),
            new("F13", 42, "f32", F13),
            new("U14", 46, "u8", U14), new("U15", 47, "u8", U15), new("U16", 48, "u8", U16),
            new("U17", 49, "u8", U17), new("U18", 50, "u8", U18), new("U19", 51, "u8", U19),
            new("S20", 52, "str23", S20),
            new("U21", 75, "u8", U21),
            new("F22", 76, "f32", F22), new("F23", 80, "f32", F23),
            new("U24", 84, "u8", U24), new("U25", 85, "u8", U25), new("U26", 86, "u8", U26),
            new("U27", 87, "u16", U27), new("U28", 89, "u16", U28),
            new("S29", 91, "str8", S29),
            new("U30", 99, "u8", U30), new("U31", 100, "u8", U31), new("U32", 101, "u8", U32), new("U33", 102, "u8", U33),
        };
    }
}
