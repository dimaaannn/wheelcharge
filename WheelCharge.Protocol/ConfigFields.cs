using System.Collections.Generic;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Каталог уставок CONFIG, доступных на запись через <c>save_config</c> — id, смещение,
    /// вид и единица для каждого поля (docs/PROTOCOL.md §4, построчные доказательства —
    /// docs/FIELD-MAP-CONFIG.md таблицы 1 и 2). Имена — те же, что в §4, чтобы имя в логе
    /// (<see cref="HwscSession"/>) и имя в доке совпадали.
    /// </summary>
    /// <remarks>
    /// Из 42 найденных вызовов <c>save_config</c> в каталог вошли только те, где известны и
    /// id, и смещение, и осмысленное имя:
    /// <list type="bullet">
    /// <item>исключены id 0x0C (телеметрия VALUES, не поле CONFIG), 0x13 (константа-очистка
    /// без своего поля) и 0x24 (команда перезагрузки, без поля);</item>
    /// <item>исключены шесть id без найденного поля CONFIG вовсе: 0x18, 0x1D, 0x1F, 0x28,
    /// 0x2C, 0x2D (docs/FIELD-MAP-CONFIG.md таблица 2 — "не найдено");</item>
    /// <item>три поля с известными id и смещением, но без имени (CONFIG №31–33, id 0x2E/0x2F/0x30)
    /// заведены закомментированными ниже — у прошивки владельца настроек 101 байт, этих
    /// полей физически нет (см. комментарий у <see cref="PowerModuleType"/>).</item>
    /// </list>
    /// Итого 30 полей. <see cref="ConfigField.Tier"/> размечает 12 из них как
    /// <see cref="ConfigFieldTier.General"/> (общий API, docs/API-SPLIT.md — id 0x07, 0x08, 0x0B,
    /// 0x14, 0x15, 0x1E, 0x20, 0x21, 0x22, 0x23, 0x26, 0x27; вместе с отдельной операцией
    /// "выход питания" 0x0C, не полем CONFIG, это и есть "13 ручек" общего API), остальные 18 —
    /// <see cref="ConfigFieldTier.Service"/> по умолчанию.
    /// </remarks>
    public static class ConfigFields
    {
        public static readonly ConfigField OutputVoltage =
            new(0x07, nameof(OutputVoltage), "В", 0, ConfigFieldKind.F32, Tier: ConfigFieldTier.General);

        public static readonly ConfigField OutputCurrent =
            new(0x08, nameof(OutputCurrent), "А", 4, ConfigFieldKind.F32, Tier: ConfigFieldTier.General);

        /// <summary>Назначение НЕ установлено — не путать с догадкой. В дампе локализации нет
        /// перевода для этого поля, экран показывает его рядом с калибровками, а сама логика
        /// живёт в прошивке зарядника (не в разобранном родном приложении).</summary>
        public static readonly ConfigField OfflineVoltage =
            new(0x09, nameof(OfflineVoltage), "В", 8, ConfigFieldKind.F32);

        /// <summary>Назначение НЕ установлено — см. <see cref="OfflineVoltage"/>.</summary>
        public static readonly ConfigField OfflineCurrent =
            new(0x0A, nameof(OfflineCurrent), "А", 12, ConfigFieldKind.F32);

        /// <summary>
        /// ⚠ Переименовано из <c>PowerOnOutput</c> (живой захват, владелец сверил с родным
        /// приложением): байт <c>1</c> на этом смещении в родном приложении показан как
        /// "при включении питание НЕ подавать" — то есть бит означает "не включать выход
        /// при старте", а не "включать". Прежнее имя лгало о направлении флага; число на
        /// проводе (0/1) не менялось, менялось только имя, чтобы оно совпадало с правдой.
        /// </summary>
        public static readonly ConfigField PowerOffAtStartup =
            new(0x0B, nameof(PowerOffAtStartup), "", 16, ConfigFieldKind.U8, Tier: ConfigFieldTier.General);

        // --- калибровки: сужают/двигают рабочий диапазон прибора (docs/PROTOCOL.md §8) ---

        public static readonly ConfigField VoltageCalibration =
            new(0x0D, nameof(VoltageCalibration), "В", 17, ConfigFieldKind.F32, IsSensitive: true);

        public static readonly ConfigField VoltageFeedbackCalibration =
            new(0x0E, nameof(VoltageFeedbackCalibration), "В", 21, ConfigFieldKind.F32, IsSensitive: true);

        public static readonly ConfigField CurrentCalibration =
            new(0x0F, nameof(CurrentCalibration), "А", 25, ConfigFieldKind.F32, IsSensitive: true);

        public static readonly ConfigField CurrentFeedbackCalibration =
            new(0x10, nameof(CurrentFeedbackCalibration), "А", 29, ConfigFieldKind.F32, IsSensitive: true);

        public static readonly ConfigField MaxVoltage =
            new(0x11, nameof(MaxVoltage), "В", 33, ConfigFieldKind.F32, IsSensitive: true);

        public static readonly ConfigField MaxCurrentSingle =
            new(0x12, nameof(MaxCurrentSingle), "А", 37, ConfigFieldKind.F32, IsSensitive: true);

        public static readonly ConfigField AutoStop =
            new(0x14, nameof(AutoStop), "", 41, ConfigFieldKind.U8, Tier: ConfigFieldTier.General);

        public static readonly ConfigField ShutdownCurrent =
            new(0x15, nameof(ShutdownCurrent), "А", 42, ConfigFieldKind.F32, Tier: ConfigFieldTier.General);

        public static readonly ConfigField FactoryParameters =
            new(0x16, nameof(FactoryParameters), "", 46, ConfigFieldKind.U8, IsSensitive: true);

        public static readonly ConfigField TempProtect =
            new(0x17, nameof(TempProtect), "°C", 47, ConfigFieldKind.U8);

        public static readonly ConfigField DisplayOption =
            new(0x19, nameof(DisplayOption), "", 48, ConfigFieldKind.U8);

        public static readonly ConfigField ProtectionCutOff =
            new(0x1A, nameof(ProtectionCutOff), "°C", 49, ConfigFieldKind.U8);

        public static readonly ConfigField FanBoost =
            new(0x1B, nameof(FanBoost), "°C", 50, ConfigFieldKind.U8);

        public static readonly ConfigField FanMaxSpeed =
            new(0x1C, nameof(FanMaxSpeed), "°C", 51, ConfigFieldKind.U8);

        public static readonly ConfigField BleName =
            new(0x1E, nameof(BleName), "", 52, ConfigFieldKind.Str, Tier: ConfigFieldTier.General);

        public static readonly ConfigField TwoStageChargingEnabled =
            new(0x20, nameof(TwoStageChargingEnabled), "", 75, ConfigFieldKind.U8, Tier: ConfigFieldTier.General);

        public static readonly ConfigField SecondaryVoltage =
            new(0x21, nameof(SecondaryVoltage), "В", 76, ConfigFieldKind.F32, Tier: ConfigFieldTier.General);

        public static readonly ConfigField SecondaryCurrent =
            new(0x22, nameof(SecondaryCurrent), "А", 80, ConfigFieldKind.F32, Tier: ConfigFieldTier.General);

        /// <summary>
        /// ⚠ Переименовано из <c>OfflineControlEnabled</c> (владелец, по снимкам родного
        /// приложения): экран подписывает это поле <c>"Button control"</c> — управление со
        /// встроенного экрана и кнопок самого прибора, а не что-то про офлайн-режим. Ключ
        /// локализации в дампе — <c>offline_control</c>, но с надписью на экране он не совпадает
        /// (у этого приложения такое не впервые — не первый разъехавшийся ключ/надпись).
        /// Доказательство собрано из двух половин: другой ученик нашёл в коде, что переключатель
        /// на этом id идёт сразу за "Control options" (<see cref="ControlOptions"/>), а на
        /// снимках владельца ровно там стоит "Button control"; поля офлайн-режима
        /// (<see cref="OfflineVoltage"/>/<see cref="OfflineCurrent"/>) на экране — отдельно,
        /// ниже, рядом с калибровками. Число на проводе не менялось, id и смещение те же.
        /// </summary>
        public static readonly ConfigField ButtonControl =
            new(0x23, nameof(ButtonControl), "", 84, ConfigFieldKind.U8, Tier: ConfigFieldTier.General);

        public static readonly ConfigField ControlOptions =
            new(0x25, nameof(ControlOptions), "", 85, ConfigFieldKind.U8);

        public static readonly ConfigField SoftStartCoefficient =
            new(0x26, nameof(SoftStartCoefficient), "", 86, ConfigFieldKind.U8, Tier: ConfigFieldTier.General);

        public static readonly ConfigField LimitPower =
            new(0x27, nameof(LimitPower), "Вт", 87, ConfigFieldKind.U16, Tier: ConfigFieldTier.General);

        public static readonly ConfigField MaxPower =
            new(0x29, nameof(MaxPower), "Вт", 89, ConfigFieldKind.U16, IsSensitive: true);

        public static readonly ConfigField DisplayLanguage =
            new(0x2A, nameof(DisplayLanguage), "", 91, ConfigFieldKind.Str);

        public static readonly ConfigField PowerModuleType =
            new(0x2B, nameof(PowerModuleType), "", 99, ConfigFieldKind.U8);

        // Три поля из CONFIG №31–33 (id 0x2E, 0x2F, 0x30) намеренно закомментированы, а не
        // заведены: у прошивки владельца настройки приходят 101 байтом (HwscConfig.ShortWireLength),
        // а эти поля лежат на смещениях 100–102 — их у этого экземпляра физически нет. Читать
        // с него нечего, запись ушла бы в пустоту. Раскомментировать, когда появится прибор
        // с полными 103 байтами.
        //
        // Имена с тех пор установлены (владелец прислал снимки родного приложения — подписи
        // там только китайские, оттого прежний поиск по английским ярлыкам их и не находил):
        // 0x2E — «интерфейс расширения», 0x2F — «ток при нескольких блоках», 0x30 — «тип экрана».
        // Держи имена ниже в согласии с docs/PROTOCOL.md §4 и docs/FIELD-MAP-CONFIG.md: разъедутся —
        // и через месяц одно и то же поле будет зваться в коде и в доке по-разному.
        //
        // public static readonly ConfigField ExtensionInterface =
        //     new(0x2E, nameof(ExtensionInterface), "", 100, ConfigFieldKind.U8);   // нет / RS485 / CAN
        //
        // public static readonly ConfigField MultiUnitCurrentMode =
        //     new(0x2F, nameof(MultiUnitCurrentMode), "", 101, ConfigFieldKind.U8);   // умно / поровну
        //
        // public static readonly ConfigField LcdType =
        //     new(0x30, nameof(LcdType), "", 102, ConfigFieldKind.U8);   // 1.69″ / 4.3″ / 2.4″

        /// <summary>Все 30 полей каталога — для перечисления в UI и для самопроверки раскладки.</summary>
        public static readonly IReadOnlyList<ConfigField> All = new[]
        {
            OutputVoltage, OutputCurrent, OfflineVoltage, OfflineCurrent, PowerOffAtStartup,
            VoltageCalibration, VoltageFeedbackCalibration, CurrentCalibration, CurrentFeedbackCalibration,
            MaxVoltage, MaxCurrentSingle, AutoStop, ShutdownCurrent, FactoryParameters, TempProtect,
            DisplayOption, ProtectionCutOff, FanBoost, FanMaxSpeed, BleName, TwoStageChargingEnabled,
            SecondaryVoltage, SecondaryCurrent, ButtonControl, ControlOptions, SoftStartCoefficient,
            LimitPower, MaxPower, DisplayLanguage, PowerModuleType,
        };
    }
}
