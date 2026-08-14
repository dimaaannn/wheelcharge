using System;
using System.Text;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Разбор кадра (CMD, PAYLOAD) в типизированное сообщение. Диспетч по CMD — docs/PROTOCOL.md §3.
    /// Известные коды ответа разбираются по своей структуре; всё остальное в диапазоне id
    /// save_config (0x07..0x30) — как подтверждение записи; прочее — <see cref="UnknownMessage"/>.
    /// Коллизия кодов: id 0x0A и 0x0C совпадают с ответами CONFIG/VALUES — различаются длиной
    /// тела (CONFIG 103 либо 101 живых байт — см. <see cref="HwscConfig.ShortWireLength"/>,
    /// VALUES ровно 46; ack короткий), при иной длине кадр уходит в SaveAck. Id 0x08 совпадает
    /// с ответом get_sn и по длине не различим — читается как серийник; ack записи id 0x08
    /// вызывающий различает контекстом (что сам послал).
    /// Decode не бросает исключений на кадрах любой длины.
    /// </summary>
    /// <remarks>
    /// ⚠ Живой прибор (docs/PROTOCOL.md §9) отвечает эхом кода запроса, а не удвоенным — эхо
    /// <c>get_config</c> (0x05) и <c>get_values</c> (0x06) совпадает с кодами других ответов
    /// старой (удвоенной) таблицы: 0x06 — это ещё и <see cref="Cmd.RespChangePass"/>. Различает
    /// только длина тела (проверяется первым, до безусловных <c>case</c> той же цифры), и
    /// порядок веток здесь важен: конкретное — раньше общего.
    /// </remarks>
    internal static class HwscDecoder
    {
        public static HwscMessage Decode(byte cmd, byte[] payload)
        {
            payload ??= Array.Empty<byte>();
            switch (cmd)
            {
                case Cmd.FwVerReq:    // живой прибор отвечает эхом (13.08.2026), не удвоенным
                case Cmd.FwVerResp:
                    return new FwVersionMessage(cmd, payload, TrimNul(payload));
                case Cmd.GetValues when payload.Length == HwscValues.WireLength:
                    // эхо 0x06 живого прибора — до безусловного RespChangePass той же цифрой ниже
                    return new ValuesMessage(cmd, payload, HwscValues.Parse(payload));
                case Cmd.RespCheckPass:
                case Cmd.RespChangePass:
                    return new PassResultMessage(cmd, payload, IsOk(payload));
                case Cmd.RespSn:
                    return new SerialNumberMessage(cmd, payload, payload);
                case Cmd.GetConfig when payload.Length == HwscConfig.WireLength || payload.Length == HwscConfig.ShortWireLength:
                case Cmd.RespConfig when payload.Length == HwscConfig.WireLength || payload.Length == HwscConfig.ShortWireLength:
                    return new ConfigMessage(cmd, payload, HwscConfig.Parse(payload));
                case Cmd.RespValues when payload.Length == HwscValues.WireLength:
                    return new ValuesMessage(cmd, payload, HwscValues.Parse(payload));
            }
            if (cmd >= Cmd.SaveConfigIdMin && cmd <= Cmd.SaveConfigIdMax)
                return new SaveAckMessage(cmd, payload, cmd, IsOk(payload));
            return new UnknownMessage(cmd, payload);
        }

        /// <summary>
        /// Успех операции. Живой прибор (`tps_2.0.1`, 13.08.2026) отвечает телом в ОДИН байт:
        /// <c>0x01</c> — принято, <c>0x00</c> — отказ; так и на пароль, и на запись уставки
        /// (проверено записью 134 → 125 В: ответ `03 07 01 08`, перечитка показала новое
        /// значение). Прежнее «статус в payload[1] == 0x02» оставлено вторым признаком — оно
        /// выведено из разбора родного приложения и может быть верно для другой ревизии.
        /// </summary>
        private static bool IsOk(byte[] payload) =>
            (payload.Length >= 1 && payload[0] == Cmd.OkStatus)
            || (payload.Length >= 2 && payload[1] == Cmd.SaveOkStatus);

        private static string TrimNul(byte[] raw)
        {
            int len = Array.IndexOf(raw, (byte)0);
            return Encoding.UTF8.GetString(raw, 0, len < 0 ? raw.Length : len);
        }
    }
}
