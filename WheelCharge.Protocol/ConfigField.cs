using System;
using System.Globalization;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Вид значения на проводе (docs/PROTOCOL.md §3, §4; таблица типов — docs/FIELD-MAP-CONFIG.md §2,
    /// колонка «тип значения»). Поля CONFIG разной породы: напряжение/ток — float32,
    /// температуры и флаги — один байт, мощности — два, имя BLE и язык — строка.
    /// <see cref="ConfigField"/> обязан нести этот вид, иначе <c>Write</c> шлёт четыре байта
    /// туда, где прибор ждёт один, — молча получает мусор при формальном "успехе".
    /// </summary>
    public enum ConfigFieldKind { F32, U8, U16, Str }

    /// <summary>
    /// К какому лицу библиотеки относится поле (docs/API-SPLIT.md, владелец 13.08.2026): общий —
    /// то, чем управляют по сегодняшней задаче; служебный — свойства железа, настраивают
    /// однажды. По умолчанию — <see cref="Service"/>: не размеченное явно поле не должно
    /// случайно всплыть в общем API.
    /// </summary>
    public enum ConfigFieldTier { Service, General }

    /// <summary>
    /// Одна уставка/калибровка CONFIG, доступная на запись через <c>save_config</c>
    /// (docs/PROTOCOL.md §3, §4). Каталог конкретных полей (<c>ConfigFields</c>, имена, id,
    /// смещения) — docs/LIB-DESIGN.md, заполняется отдельно из docs/FIELD-MAP-CONFIG.md; здесь —
    /// только тип и механизм чтения/записи, которому всё равно, какие поля в каталоге есть.
    /// </summary>
    /// <param name="Id">Код команды <c>save_config(id, value)</c> — docs/PROTOCOL.md §3.</param>
    /// <param name="Name">Человеческое имя для UI/логов.</param>
    /// <param name="Unit">Единица измерения (В, А, °C…) либо пустая строка.</param>
    /// <param name="ConfigOffset">
    /// Смещение этого же значения в теле CONFIG (docs/PROTOCOL.md §4). Одно поле — один id и одно
    /// смещение: иначе «записать и проверить» сверяет не то, что писали (docs/LIB-DESIGN.md).
    /// </param>
    /// <param name="Kind">Вид значения на проводе — определяет длину и сериализацию/чтение.</param>
    /// <param name="IsSensitive">
    /// Калибровка или иная уставка, способная вывести модуль за рабочий диапазон (сужен
    /// перепайкой у этого прибора — docs/PROTOCOL.md §8): калибровки (0x0D/0x0E/0x0F/0x10),
    /// максимумы и заводской доступ. Приложению есть за что зацепиться, чтобы не пускать
    /// к ним руки без явного намерения; сам механизм записи это не блокирует — решение
    /// (спрашивать пароль, второе подтверждение…) остаётся потребителю.
    /// </param>
    /// <param name="Tier">Общий или служебный API (docs/API-SPLIT.md) — см. <see cref="ConfigFieldTier"/>.</param>
    public sealed record ConfigField(byte Id, string Name, string Unit, int ConfigOffset, ConfigFieldKind Kind,
        bool IsSensitive = false, ConfigFieldTier Tier = ConfigFieldTier.Service)
    {
        /// <summary>
        /// Тело <c>save_config(Id, value)</c> по виду поля: f32 → 4 байта, u8 → 1, u16 → 2.
        /// Строковые поля (имя BLE, язык) через float не пишутся в принципе — это не то же
        /// самое действие, и вызов явно отказывает, а не подсовывает четыре байта мусора.
        /// Для них — перегрузка <see cref="SerializeValue(string)"/>.
        /// </summary>
        /// <exception cref="NotSupportedException"><see cref="Kind"/> — <c>Str</c>.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Для <c>U8</c>/<c>U16</c>: значение дробное либо не влезает в диапазон типа.
        /// </exception>
        public byte[] SerializeValue(float value) => Kind switch
        {
            ConfigFieldKind.F32 => Payload.F32(value),
            ConfigFieldKind.U8 => Payload.U8(RequireWholeInRange(value, byte.MinValue, byte.MaxValue, "u8")),
            ConfigFieldKind.U16 => Payload.U16(RequireWholeInRange(value, ushort.MinValue, ushort.MaxValue, "u16")),
            ConfigFieldKind.Str => throw NotNumeric(),
            _ => throw new NotSupportedException($"ConfigField: неизвестный вид {Kind}"),
        };

        /// <summary>
        /// Тело <c>save_config(Id, value)</c> для строкового поля: UTF-8 байты как есть —
        /// docs/PROTOCOL.md §3, общее правило записи ("строка → UTF-8 байты"), без NUL и без
        /// выравнивания под длину поля CONFIG. Живого захвата именно записи строкового поля
        /// нет — используется общее правило протокола, не догадка сверх него.
        /// </summary>
        /// <exception cref="NotSupportedException"><see cref="Kind"/> — не <c>Str</c>.</exception>
        public byte[] SerializeValue(string value)
        {
            if (Kind != ConfigFieldKind.Str)
                throw new NotSupportedException(
                    $"ConfigField \"{Name}\" (id=0x{Id:x2}) — не строковое поле ({Kind}), Write(string) для него не определена.");
            return Payload.Utf8(value ?? string.Empty);
        }

        /// <summary>
        /// Текущее значение этого поля в уже разобранном CONFIG, приведённое к float. Ищет
        /// запись по <see cref="ConfigOffset"/> в <see cref="HwscConfig.ToFields"/> — не
        /// завязано на то, как называется соответствующее свойство <see cref="HwscConfig"/>,
        /// но проверяет, что вид на проводе (§4) совпадает с заявленным <see cref="Kind"/>:
        /// рассинхрон каталога с раскладкой должен упасть здесь, а не соврать числом.
        /// </summary>
        /// <exception cref="NotSupportedException"><see cref="Kind"/> — <c>Str</c>.</exception>
        /// <exception cref="ArgumentException">
        /// В CONFIG нет поля с таким смещением, либо его вид на проводе не совпадает с <see cref="Kind"/>.
        /// </exception>
        public float ReadFrom(HwscConfig config)
        {
            if (config is null) throw new ArgumentNullException(nameof(config));
            if (Kind == ConfigFieldKind.Str) throw NotNumeric();

            foreach (var f in config.ToFields())
            {
                if (f.Offset != ConfigOffset) continue;
                if (!WireTypeMatches(f.Type))
                    throw new ArgumentException(
                        $"CONFIG: поле @{ConfigOffset} на проводе имеет тип \"{f.Type}\", а ConfigField \"{Name}\" " +
                        $"объявлен как {Kind} — каталог разошёлся с раскладкой", nameof(config));
                return Convert.ToSingle(f.Value, CultureInfo.InvariantCulture);
            }

            throw new ArgumentException($"CONFIG: нет поля со смещением {ConfigOffset} (\"{Name}\")", nameof(config));
        }

        private bool WireTypeMatches(string wireType) => Kind switch
        {
            ConfigFieldKind.F32 => wireType == "f32",
            ConfigFieldKind.U8 => wireType == "u8",
            ConfigFieldKind.U16 => wireType == "u16",
            _ => false,
        };

        private NotSupportedException NotNumeric() => new(
            $"ConfigField \"{Name}\" (id=0x{Id:x2}) — строковое поле (BLE-имя/язык), " +
            "числового значения не несёт и через Write(float)/ReadFrom не пишется/не читается " +
            "(для записи строки — SerializeValue(string))");

        private static int RequireWholeInRange(float value, int min, int max, string wireType)
        {
            if (MathF.Floor(value) != value || value < min || value > max)
                throw new ArgumentOutOfRangeException(nameof(value), value,
                    $"ConfigField: {value} не влезает в {wireType} ({min}..{max}, целое)");
            return (int)value;
        }
    }
}
