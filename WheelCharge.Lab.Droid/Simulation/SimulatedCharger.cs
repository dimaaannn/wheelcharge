using System.Text;
using WheelCharge.Protocol;
using WheelCharge.Ui.Droid;

namespace WheelCharge.Lab.Droid.Simulation;

/// <summary>
/// Стендовая сторона шва: <see cref="IChargerDevice"/> без прибора. Отвечает на те же три чтения и
/// те же тринадцать ручек, что живой GULI, — экраны разницы не видят.
/// </summary>
/// <remarks>
/// <para>
/// <b>Настройки хранятся байтами, а не полями.</b> CONFIG — тот самый массив, что приходит по
/// проводу, и отдаётся он через настоящий <see cref="HwscConfig.Parse"/>; запись кладёт в него
/// <see cref="ConfigField.SerializeValue(float)"/> по <see cref="ConfigField.ConfigOffset"/>. Так
/// стенд не заводит своей таблицы «поле → свойство», которая разошлась бы с раскладкой протокола
/// молча, и заодно проверяет саму раскладку: записал уставку — увидел её на экране в том же виде,
/// в каком её прочтёт прибор.
/// </para>
/// <para>
/// То же и с телеметрией: 46 байт по смещениям §5 и настоящий <see cref="HwscValues.Parse"/> —
/// включая перевёрнутый байт выхода (<c>0</c> = включено), на котором приложение уже однажды
/// обожглось.
/// </para>
/// <para>
/// Кадров, сумм и <c>HwscSession</c> здесь нет: шов проведён выше провода. Что теряется — переписка
/// и кодек; они закрыты своими тестами и проверены на приборе, а экранам не видны вовсе.
/// </para>
/// </remarks>
public sealed class SimulatedCharger : IChargerDevice
{
    /// <summary>Задержка на запись — прибор отвечает не мгновенно, и «записываю…» обязано успеть
    /// показаться. Меньше настоящего обмена, но не ноль: ноль спрятал бы целое состояние экрана.</summary>
    private static readonly TimeSpan WriteLatency = TimeSpan.FromMilliseconds(180);

    private readonly byte[] _config = new byte[HwscConfig.WireLength];
    private readonly Random _noise = new(20260813);

    public ChargeRun Run { get; } = new();

    public SimulatedCharger()
    {
        Set(ConfigFields.OutputVoltage, 100.8f);      // 24S — Sherman и родня
        Set(ConfigFields.OutputCurrent, 5f);
        Set(ConfigFields.ShutdownCurrent, 0.4f);
        Set(ConfigFields.AutoStop, 1f);
        Set(ConfigFields.PowerOffAtStartup, 1f);      // бит правды: «НЕ подавать при включении»
        Set(ConfigFields.TwoStageChargingEnabled, 0f);
        Set(ConfigFields.SecondaryVoltage, 84f);
        Set(ConfigFields.SecondaryCurrent, 2f);
        Set(ConfigFields.LimitPower, 1500f);
        Set(ConfigFields.SoftStartCoefficient, 5f);
        Set(ConfigFields.ButtonControl, 1f);
        Set(ConfigFields.TempProtect, 70f);
        Set(ConfigFields.FanBoost, 45f);
        Set(ConfigFields.FanMaxSpeed, 60f);
        // Потолок как у настоящего прибора владельца (120–170 В, слово владельца 14.08.2026):
        // приборов много и диапазоны у них разные, но стенд должен изображать правдоподобный, а
        // не самый узкий — иначе набор «Sherman L» из коробки на стенде всегда отвергается, и
        // демонстрация показывает отказ вместо работы.
        Set(ConfigFields.MaxVoltage, 170f);
        Set(ConfigFields.MaxCurrentSingle, 8f);
        Set(ConfigFields.MaxPower, 1800f);
        SetString(ConfigFields.BleName, "GULI-LAB", 23);
        SetString(ConfigFields.DisplayLanguage, "ru", 8);
    }

    /// <summary>Уставка напряжения, как её сейчас видит «прибор» — стенду она нужна для подписей
    /// своих ручек, а читается тем же путём, что и экраном.</summary>
    public float SetpointVolts => ConfigValue.TryRead(ConfigFields.OutputVoltage, Config) ?? 0f;
    public float SetpointAmps => ConfigValue.TryRead(ConfigFields.OutputCurrent, Config) ?? 0f;

    private HwscConfig Config => HwscConfig.Parse(_config);

    // ------------------------------------------------------------- чтения

    public Task<HwscConfig> ReadConfigAsync(CancellationToken ct) => Task.FromResult(Config);

    public Task<HwscValues> ReadValuesAsync(CancellationToken ct)
    {
        float setV = SetpointVolts, setA = SetpointAmps;
        var pack = Run.Read(setV, setA);

        float mainsVolts = 231.5f + (float)(_noise.NextDouble() - 0.5) * 1.6f;
        float frequency = 50f + (float)(_noise.NextDouble() - 0.5) * 0.06f;
        float efficiency = 93.6f - pack.LoadFraction * 1.4f;
        float outputWatts = pack.Volts * pack.Amps;
        float mainsAmps = outputWatts <= 0 ? 0.03f : outputWatts / (efficiency / 100f * mainsVolts);
        float temperature = 27.5f + pack.LoadFraction * 21f + (float)(_noise.NextDouble() - 0.5);

        var body = new byte[HwscValues.WireLength];
        PutF32(body, 0, mainsVolts);
        PutF32(body, 4, mainsAmps);
        PutF32(body, 8, frequency);
        PutF32(body, 12, temperature);
        PutF32(body, 16, temperature - 3.2f);
        PutF32(body, 20, pack.Volts);
        PutF32(body, 24, pack.Amps);
        PutF32(body, 28, pack.LoadFraction * 100f);
        PutF32(body, 32, efficiency);
        // ⚠ Байт выхода перевёрнут: 0 — замкнут (включено), 1 — разомкнут. Стенд пишет его
        // именно так, как прибор, чтобы разбор проходил ту же инверсию, а не мимо неё.
        body[36] = Run.Running ? (byte)0 : (byte)1;
        PutF32(body, 37, pack.ChargedAmpHours);
        PutF32(body, 41, pack.ChargedWattHours);
        body[45] = 1;

        return Task.FromResult(HwscValues.Parse(body));
    }

    // ------------------------------------------------------------- тринадцать ручек

    public Task<WriteResult> SetOutputAsync(bool on, CancellationToken ct)
    {
        Run.Running = on;
        return Accept(ct);
    }

    public Task<WriteResult> SetVoltageAsync(float volts, CancellationToken ct) => Write(ConfigFields.OutputVoltage, volts, ct);
    public Task<WriteResult> SetCurrentAsync(float amps, CancellationToken ct) => Write(ConfigFields.OutputCurrent, amps, ct);
    public Task<WriteResult> SetShutdownCurrentAsync(float amps, CancellationToken ct) => Write(ConfigFields.ShutdownCurrent, amps, ct);
    public Task<WriteResult> SetAutoStopAsync(bool enabled, CancellationToken ct) => Write(ConfigFields.AutoStop, enabled ? 1f : 0f, ct);
    public Task<WriteResult> SetPowerOffAtStartupAsync(bool enabled, CancellationToken ct) => Write(ConfigFields.PowerOffAtStartup, enabled ? 1f : 0f, ct);
    public Task<WriteResult> SetTwoStageChargingEnabledAsync(bool enabled, CancellationToken ct) => Write(ConfigFields.TwoStageChargingEnabled, enabled ? 1f : 0f, ct);
    public Task<WriteResult> SetSecondaryVoltageAsync(float volts, CancellationToken ct) => Write(ConfigFields.SecondaryVoltage, volts, ct);
    public Task<WriteResult> SetSecondaryCurrentAsync(float amps, CancellationToken ct) => Write(ConfigFields.SecondaryCurrent, amps, ct);
    public Task<WriteResult> SetLimitPowerAsync(float watts, CancellationToken ct) => Write(ConfigFields.LimitPower, watts, ct);
    public Task<WriteResult> SetSoftStartCoefficientAsync(float value, CancellationToken ct) => Write(ConfigFields.SoftStartCoefficient, value, ct);
    public Task<WriteResult> SetButtonControlAsync(bool enabled, CancellationToken ct) => Write(ConfigFields.ButtonControl, enabled ? 1f : 0f, ct);

    public async Task<WriteResult> SetBleNameAsync(string name, CancellationToken ct)
    {
        await Task.Delay(WriteLatency, ct);
        SetString(ConfigFields.BleName, name, 23);
        return new WriteResult(true);
    }

    /// <summary>
    /// Отказ прибора — тоже состояние экрана, и его надо видеть глазами: «прибор отверг запись»
    /// заметнее «принято» не на словах, а фоном и жирным. Стенд отвергает то, чего живой прибор
    /// физически не даст (уставка выше своего же потолка <see cref="ConfigFields.MaxVoltage"/> или
    /// ток выше <see cref="ConfigFields.MaxCurrentSingle"/>) — не случайным броском монеты: иначе
    /// снимок не воспроизвести.
    /// </summary>
    private async Task<WriteResult> Write(ConfigField field, float value, CancellationToken ct)
    {
        await Task.Delay(WriteLatency, ct);

        if (field == ConfigFields.OutputVoltage && value > (ConfigValue.TryRead(ConfigFields.MaxVoltage, Config) ?? float.MaxValue))
            return new WriteResult(false);
        if (field == ConfigFields.OutputCurrent && value > (ConfigValue.TryRead(ConfigFields.MaxCurrentSingle, Config) ?? float.MaxValue))
            return new WriteResult(false);

        // Дробное значение в однобайтовое поле роняет сериализацию ещё до провода — ровно так же,
        // как в бою (HwscSession.WriteAsync проверяет вид ДО отправки), и экран одинаково прочтёт
        // это как «нет ответа». Не глушим: расхождение стенда с боем тут было бы враньём.
        Set(field, value);
        return new WriteResult(true);
    }

    private async Task<WriteResult> Accept(CancellationToken ct)
    {
        await Task.Delay(WriteLatency, ct);
        return new WriteResult(true);
    }

    // ------------------------------------------------------------- байты настроек

    private void Set(ConfigField field, float value)
    {
        var bytes = field.SerializeValue(value);
        Array.Copy(bytes, 0, _config, field.ConfigOffset, bytes.Length);
    }

    private void SetString(ConfigField field, string value, int fieldLength)
    {
        Array.Clear(_config, field.ConfigOffset, fieldLength);
        var bytes = Encoding.UTF8.GetBytes(value);
        Array.Copy(bytes, 0, _config, field.ConfigOffset, Math.Min(bytes.Length, fieldLength - 1));
    }

    private static void PutF32(byte[] buffer, int offset, float value)
    {
        var bytes = BitConverter.GetBytes(value);
        if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
        Array.Copy(bytes, 0, buffer, offset, 4);
    }
}
