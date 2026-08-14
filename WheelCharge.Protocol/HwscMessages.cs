namespace WheelCharge.Protocol
{
    /// <summary>
    /// Типизированное сообщение от прибора: результат <see cref="HwscDecoder.Decode"/>.
    /// <see cref="Cmd"/> — код, с которым реально пришёл кадр; <see cref="RawPayload"/> —
    /// сырое тело без изменений (на случай, если разбор что-то не учёл).
    /// </summary>
    public abstract record HwscMessage(byte Cmd, byte[] RawPayload);

    /// <summary>Ответ на get_fw_ver (CMD 0x02): версия ПО, UTF-8, обрезанная по NUL.</summary>
    public sealed record FwVersionMessage(byte Cmd, byte[] RawPayload, string Version)
        : HwscMessage(Cmd, RawPayload);

    /// <summary>Ответ на get_sn (CMD 0x08): серийник как сырые байты.</summary>
    public sealed record SerialNumberMessage(byte Cmd, byte[] RawPayload, byte[] Serial)
        : HwscMessage(Cmd, RawPayload);

    /// <summary>Ответ на get_config (CMD 0x0A): разобранная структура CONFIG (docs/PROTOCOL.md §4).</summary>
    public sealed record ConfigMessage(byte Cmd, byte[] RawPayload, HwscConfig Config)
        : HwscMessage(Cmd, RawPayload);

    /// <summary>Ответ на get_values (CMD 0x0C): разобранная телеметрия VALUES (docs/PROTOCOL.md §5).</summary>
    public sealed record ValuesMessage(byte Cmd, byte[] RawPayload, HwscValues Values)
        : HwscMessage(Cmd, RawPayload);

    /// <summary>
    /// Подтверждение save_config: эхо id в CMD, статус на <c>payload[1]</c> (docs/PROTOCOL.md §3).
    /// </summary>
    public sealed record SaveAckMessage(byte Cmd, byte[] RawPayload, byte Id, bool Ok)
        : HwscMessage(Cmd, RawPayload);

    /// <summary>
    /// Результат check_pass (CMD 0x04) или change_pass (CMD 0x06): статус на <c>payload[1]</c>
    /// (docs/PROTOCOL.md §9).
    /// </summary>
    public sealed record PassResultMessage(byte Cmd, byte[] RawPayload, bool Ok)
        : HwscMessage(Cmd, RawPayload);

    /// <summary>Кадр с CMD, не опознанным декодером — тело доступно как есть.</summary>
    public sealed record UnknownMessage(byte Cmd, byte[] RawPayload)
        : HwscMessage(Cmd, RawPayload);
}
