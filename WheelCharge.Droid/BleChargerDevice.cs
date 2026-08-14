using WheelCharge.Protocol;
using WheelCharge.Ui.Droid;

namespace WheelCharge.Droid;

/// <summary>
/// Боевая сторона шва: <see cref="IChargerDevice"/> поверх живого прибора. Ровно переадресация в
/// общий API библиотеки (<see cref="Charger"/>) — ни одного решения, ни одной строчки своей логики:
/// всё, что здесь можно было бы «улучшить», на стенде не проверяется и потому здесь запрещено.
/// </summary>
/// <remarks>
/// Почему нельзя было объявить, что <see cref="Charger"/> сам реализует интерфейс: библиотека
/// протокола проверена на приборе и не трогается (слово владельца) — значит переходник живёт
/// здесь, у того, кому он нужен.
/// </remarks>
internal sealed class BleChargerDevice(Charger charger) : IChargerDevice
{
    public Task<HwscConfig> ReadConfigAsync(CancellationToken ct) => charger.ReadConfigAsync(ct);
    public Task<HwscValues> ReadValuesAsync(CancellationToken ct) => charger.ReadValuesAsync(ct);

    public Task<WriteResult> SetOutputAsync(bool on, CancellationToken ct) => charger.SetOutputAsync(on, ct);
    public Task<WriteResult> SetVoltageAsync(float volts, CancellationToken ct) => charger.SetVoltageAsync(volts, ct);
    public Task<WriteResult> SetCurrentAsync(float amps, CancellationToken ct) => charger.SetCurrentAsync(amps, ct);
    public Task<WriteResult> SetShutdownCurrentAsync(float amps, CancellationToken ct) => charger.SetShutdownCurrentAsync(amps, ct);
    public Task<WriteResult> SetAutoStopAsync(bool enabled, CancellationToken ct) => charger.SetAutoStopAsync(enabled, ct);
    public Task<WriteResult> SetPowerOffAtStartupAsync(bool enabled, CancellationToken ct) => charger.SetPowerOffAtStartupAsync(enabled, ct);
    public Task<WriteResult> SetTwoStageChargingEnabledAsync(bool enabled, CancellationToken ct) => charger.SetTwoStageChargingEnabledAsync(enabled, ct);
    public Task<WriteResult> SetSecondaryVoltageAsync(float volts, CancellationToken ct) => charger.SetSecondaryVoltageAsync(volts, ct);
    public Task<WriteResult> SetSecondaryCurrentAsync(float amps, CancellationToken ct) => charger.SetSecondaryCurrentAsync(amps, ct);
    public Task<WriteResult> SetLimitPowerAsync(float watts, CancellationToken ct) => charger.SetLimitPowerAsync(watts, ct);
    public Task<WriteResult> SetSoftStartCoefficientAsync(float value, CancellationToken ct) => charger.SetSoftStartCoefficientAsync(value, ct);
    public Task<WriteResult> SetBleNameAsync(string name, CancellationToken ct) => charger.SetBleNameAsync(name, ct);
    public Task<WriteResult> SetButtonControlAsync(bool enabled, CancellationToken ct) => charger.SetButtonControlAsync(enabled, ct);
}
