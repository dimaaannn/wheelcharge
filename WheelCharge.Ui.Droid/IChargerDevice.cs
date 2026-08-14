using WheelCharge.Protocol;

namespace WheelCharge.Ui.Droid;

/// <summary>
/// Прибор глазами экрана: три чтения и тринадцать ручек — ровно общий API библиотеки
/// (<see cref="Charger"/>, docs/API-SPLIT.md), метод в метод. <b>Это и есть шов</b>, ради которого
/// заведена библиотека: выше него — вёрстка, ниже — «откуда числа». В бою за интерфейсом стоит
/// живой GULI по BLE (<c>WheelCharge.Droid/BleChargerDevice.cs</c>), на стенде — выдумка
/// (<c>WheelCharge.Lab.Droid/Simulation/SimulatedCharger.cs</c>), и оба показывают ОДИН И ТОТ ЖЕ
/// код экрана.
/// </summary>
/// <remarks>
/// <para>
/// Почему повторены имена <see cref="Charger"/>, а не заведён общий <c>WriteAsync(ConfigField…)</c>
/// на все случаи: узкий вход — это и есть решение владельца о разделении API. Общая запись пускала
/// бы экран в служебные поля (калибровки, пределы) мимо явной двери <see cref="Charger.Service"/>,
/// и разделение, ради которого библиотеку резали, держалось бы на честном слове. Цена — тринадцать
/// однострочных переадресаций в бою; она видна и не растёт сама по себе.
/// </para>
/// <para>
/// Тип прибора здесь и остановлен: <see cref="HwscConfig"/>/<see cref="HwscValues"/> —
/// протокольные записи, их разбирает и собирает библиотека. Стенд не выдумывает своих структур:
/// его выдумка кончается там же, где у боя кончается провод.
/// </para>
/// </remarks>
public interface IChargerDevice
{
    // --------------------------------------------------------------- три операции чтения

    Task<HwscConfig> ReadConfigAsync(CancellationToken ct);
    Task<HwscValues> ReadValuesAsync(CancellationToken ct);

    // --------------------------------------------------------------- тринадцать ручек

    Task<WriteResult> SetOutputAsync(bool on, CancellationToken ct);
    Task<WriteResult> SetVoltageAsync(float volts, CancellationToken ct);
    Task<WriteResult> SetCurrentAsync(float amps, CancellationToken ct);
    Task<WriteResult> SetShutdownCurrentAsync(float amps, CancellationToken ct);
    Task<WriteResult> SetAutoStopAsync(bool enabled, CancellationToken ct);
    Task<WriteResult> SetPowerOffAtStartupAsync(bool enabled, CancellationToken ct);
    Task<WriteResult> SetTwoStageChargingEnabledAsync(bool enabled, CancellationToken ct);
    Task<WriteResult> SetSecondaryVoltageAsync(float volts, CancellationToken ct);
    Task<WriteResult> SetSecondaryCurrentAsync(float amps, CancellationToken ct);
    Task<WriteResult> SetLimitPowerAsync(float watts, CancellationToken ct);
    Task<WriteResult> SetSoftStartCoefficientAsync(float value, CancellationToken ct);
    Task<WriteResult> SetBleNameAsync(string name, CancellationToken ct);
    Task<WriteResult> SetButtonControlAsync(bool enabled, CancellationToken ct);
}
