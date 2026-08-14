namespace WheelCharge.Protocol
{
    /// <summary>
    /// Готовый кадр для отправки вместе с кодом ответа, которого он ждёт, и человеческим именем
    /// операции для лога. Пара кадр+ответ, а не два отдельных аргумента вызова:
    /// <see cref="ExpectedCmd"/> — свойство запроса, а не то, что вызывающий обязан помнить сам
    /// и может перепутать (docs/LIB-DESIGN.md, «Слой запросов»).
    /// </summary>
    internal readonly record struct HwscRequest(byte[] Frame, byte ExpectedCmd, string Name);

    /// <summary>
    /// Что послать и какого ответа ждать — весь протокол в одном месте (docs/PROTOCOL.md §3).
    /// Держит закон <c>rx = 2×tx</c> (кроме <c>save_config</c>, где ответ — эхо того же id),
    /// чтобы потребителю не пришлось повторять это знание и путать направления кода 0x02
    /// (искуплённая 13.08.2026 ошибка).
    /// </summary>
    internal static class HwscRequests
    {
        // Живой прибор (прошивка `tps_2.0.1`, 13.08.2026) отвечает ЭХОМ кода запроса: на 0x01
        // приходит 0x01 («tps_2.0.1»), на 0x05 — 0x05 (настройки), на 0x06 — 0x06 (телеметрия).
        // Закон «rx = 2×tx», выведенный когда-то из таблицы вызовов, у этой прошивки не
        // выполняется — подтверждено живым прибором, поэтому ждём СТРОГО эхо (владелец,
        // 13.08.2026: разведочная терпимость к «любому ответу» снята — она прятала бы
        // рассинхрон от того, кто библиотеку не писал).
        public static HwscRequest FirmwareVersion() =>
            new(FrameCodec.Build(Cmd.FwVerReq), Cmd.FwVerReq, "get_fw_ver");

        public static HwscRequest SerialNumber() =>
            new(FrameCodec.Build(Cmd.Sn), Cmd.Sn, "get_sn");

        public static HwscRequest Config() =>
            new(FrameCodec.Build(Cmd.GetConfig), Cmd.GetConfig, "get_config");

        public static HwscRequest Values() =>
            new(FrameCodec.Build(Cmd.GetValues), Cmd.GetValues, "get_values");

        public static HwscRequest CheckPassword(string password) =>
            new(FrameCodec.Build(Cmd.CheckPass, Password.CheckPassPayload(password)), Cmd.CheckPass, "check_pass");

        public static HwscRequest ChangePassword(string oldPassword, string newPassword) =>
            new(FrameCodec.Build(Cmd.ChangePass, Password.ChangePassPayload(oldPassword, newPassword)), Cmd.RespChangePass, "change_pass");

        /// <summary>
        /// <c>save_config(field.Id, value)</c>. Ответ — эхо того же id (docs/PROTOCOL.md §3), поэтому
        /// <see cref="HwscRequest.ExpectedCmd"/> здесь равен <see cref="ConfigField.Id"/>, а не
        /// удвоенному коду, как у остальных запросов. Тело сериализуется по
        /// <see cref="ConfigField.Kind"/> — f32/u8/u16 разной длины, не всегда все четыре байта
        /// (docs/FIELD-MAP-CONFIG.md §2): поле разной породы получало бы мусор при вере "всегда float32".
        /// </summary>
        public static HwscRequest Write(ConfigField field, float value)
        {
            if (field is null) throw new System.ArgumentNullException(nameof(field));
            return new(FrameCodec.Build(field.Id, field.SerializeValue(value)), field.Id, $"save_config({field.Name}, id=0x{field.Id:x2})");
        }

        /// <summary>То же для строковых полей (имя BLE, язык экрана) — см. <see cref="ConfigField.SerializeValue(string)"/>.</summary>
        public static HwscRequest Write(ConfigField field, string value)
        {
            if (field is null) throw new System.ArgumentNullException(nameof(field));
            return new(FrameCodec.Build(field.Id, field.SerializeValue(value)), field.Id, $"save_config({field.Name}, id=0x{field.Id:x2})");
        }

        /// <summary>
        /// Кнопка "Open output"/"Close output" — <c>save_config(Cmd.OutputOnId, 0/1)</c>. Не поле
        /// CONFIG (в отличие от <see cref="Write"/>) — состояние выхода читается из
        /// <c>VALUES.OutputOn</c>, а не перечиткой CONFIG (docs/PROTOCOL.md §3).
        /// </summary>
        /// <remarks>
        /// ⚠ ПОЛЯРНОСТЬ ОБРАТНАЯ ИНТУИЦИИ — живой захват, владелец сверил с родным приложением:
        /// байт <c>0</c> = выход ЗАМКНУТ (включён), байт <c>1</c> = РАЗОМКНУТ (выключен). Тот же
        /// сдвиг и в <see cref="HwscValues.OutputOn"/>. Ранее здесь стояло <c>on ? 1 : 0</c> —
        /// кнопка "включить" на деле РАЗМЫКАЛА выход; цена такой ошибки — чужое железо на выходе.
        /// Не заводить в вызывающем коде свои 0/1 — только через этот метод.
        /// </remarks>
        public static HwscRequest SetOutput(bool on)
        {
            const byte Closed = 0;   // выход включён (замкнут)
            const byte Open = 1;     // выход выключен (разомкнут)
            byte wire = on ? Closed : Open;

            return new(FrameCodec.Build(Cmd.OutputOnId, Payload.U8(wire)), Cmd.OutputOnId,
                $"save_config(output_on={(on ? "close→0" : "open→1")}, id=0x{Cmd.OutputOnId:x2})");
        }
    }
}
