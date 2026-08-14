namespace WheelCharge.Ui.Droid.Presets;

/// <summary>Одна пара «уставка → значение» внутри набора. <c>FieldId</c> — код команды
/// <c>save_config</c> (то же число, что <c>ConfigField.Id</c> в библиотеке) — набор не хранит
/// ссылку на объект каталога, только число, чтобы пережить пересборку каталога без миграции
/// хранилища.</summary>
public sealed record PresetSetpoint(byte FieldId, float Value);

/// <summary>
/// Быстрый набор (docs/APP-DESIGN.md §2.4) — «Sherman 100.8 В / 5 А» одним нажатием. Модель — список
/// пар, не два жёстких поля «напряжение/ток»: сейчас редактируются только они (общий API пока не
/// предлагает больше), но когда наберётся третье/четвёртое значение, хранилище и файл не
/// меняются — только то, что показывает диалог редактирования.
/// </summary>
/// <remarks>
/// Без привязки к MAC/колесу (владелец пока не просил) — HWSC не знает о колёсах WheelTalk и не
/// заводит с ними связь; имя — свободный текст, который человек пишет сам.
/// </remarks>
public sealed record Preset(string Id, string Name, IReadOnlyList<PresetSetpoint> Setpoints)
{
    public float? Voltage => Setpoints.FirstOrDefault(s => s.FieldId == ConfigIds.OutputVoltage)?.Value;
    public float? Current => Setpoints.FirstOrDefault(s => s.FieldId == ConfigIds.OutputCurrent)?.Value;
}

/// <summary>Голые числа id, без ссылки на <c>ConfigFields</c> — набор живёт в приложении, а не в
/// библиотеке, и не должен тянуть за собой её типы туда, где хватит числа.</summary>
public static class ConfigIds
{
    public const byte OutputVoltage = 0x07;
    public const byte OutputCurrent = 0x08;
}
