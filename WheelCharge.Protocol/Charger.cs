using System;
using System.Threading;
using System.Threading.Tasks;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Общий API (docs/API-SPLIT.md, владелец 13.08.2026) — то, чем управляют по сегодняшней
    /// задаче: тринадцать ручек и три операции чтения. Сервисные уставки (калибровки,
    /// пределы, свойства железа) сюда намеренно не попадают — ни записи, ни перечисления;
    /// за ними — <see cref="Service"/>, явная дверь. Один вход на прибор, а не пара
    /// классов-близнецов: сервисный говорит по той же сессии, что и общий.
    /// </summary>
    /// <remarks>
    /// Имя нарочно не <c>WheelCharge</c> — тип с именем ведущего сегмента собственного
    /// пространства имён (<c>WheelCharge.Protocol</c>) сталкивает компилятор лбом со своим
    /// же namespace на каждом использовании через полное имя.
    /// </remarks>
    public sealed class Charger
    {
        private readonly HwscSession _session;

        /// <summary>
        /// Служебный API — все 30 уставок каталога (<see cref="ConfigFields"/>), читать и
        /// писать без ограничений: запрет — дело приложения, не библиотеки (решение владельца).
        /// Слово <c>Service</c> в вызове — само предупреждение: случайно сюда не попадёшь,
        /// написал — значит увидел, что пишешь.
        /// </summary>
        public ChargerService Service { get; }

        public Charger(HwscSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            Service = new ChargerService(session);
        }

        // --------------------------------------------------------- три операции чтения

        /// <summary>Телеметрия: напряжение, ток, мощность, температуры, состояние выхода.
        /// Хозяин опрашивает сам — таймера здесь нет.</summary>
        public Task<HwscValues> ReadValuesAsync(CancellationToken ct) => _session.ReadValuesAsync(ct);

        /// <summary>Текущее содержимое настроек прибора.</summary>
        public Task<HwscConfig> ReadConfigAsync(CancellationToken ct) => _session.ReadConfigAsync(ct);

        /// <summary>Вход по паролю. Пароля на приборе может не быть вовсе — не обязателен,
        /// но отвергнутый запирает прибор до переподключения.</summary>
        public Task<bool> CheckPasswordAsync(string password, CancellationToken ct) => _session.CheckPasswordAsync(password, ct);

        // --------------------------------------------------------------- тринадцать ручек

        /// <summary>Выход питания вкл/выкл (id 0x0C — не поле CONFIG, состояние в VALUES.OutputOn).</summary>
        public Task<WriteResult> SetOutputAsync(bool on, CancellationToken ct) => _session.SetOutputAsync(on, ct);

        /// <summary>Уставка выходного напряжения (id 0x07) — главная ручка.</summary>
        public Task<WriteResult> SetVoltageAsync(float volts, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.OutputVoltage, volts, ct);

        /// <summary>Уставка выходного тока (id 0x08).</summary>
        public Task<WriteResult> SetCurrentAsync(float amps, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.OutputCurrent, amps, ct);

        /// <summary>Ток отключения — до какого тока заряжать (id 0x15).</summary>
        public Task<WriteResult> SetShutdownCurrentAsync(float amps, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.ShutdownCurrent, amps, ct);

        /// <summary>Автостоп по достижении тока отсечки (id 0x14).</summary>
        public Task<WriteResult> SetAutoStopAsync(bool enabled, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.AutoStop, enabled ? 1f : 0f, ct);

        /// <summary>
        /// **НЕ подавать** питание при включении прибора (id 0x0B): <c>enabled = true</c> —
        /// выход при старте остаётся разомкнутым.
        /// <para>
        /// Полярность обратная интуиции, как и у самого выхода: байт <c>1</c> у этого поля
        /// родное приложение показывает как «при включении питание НЕ подавать» (живой захват
        /// 13.08.2026). Прежний текст этого комментария утверждал обратное — ровно тот же
        /// капкан, что однажды заставил кнопку «включить» размыкать выход.
        /// </para>
        /// </summary>
        public Task<WriteResult> SetPowerOffAtStartupAsync(bool enabled, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.PowerOffAtStartup, enabled ? 1f : 0f, ct);

        /// <summary>Двухступенчатая зарядка включена (id 0x20).</summary>
        public Task<WriteResult> SetTwoStageChargingEnabledAsync(bool enabled, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.TwoStageChargingEnabled, enabled ? 1f : 0f, ct);

        /// <summary>Напряжение второй ступени (id 0x21).</summary>
        public Task<WriteResult> SetSecondaryVoltageAsync(float volts, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.SecondaryVoltage, volts, ct);

        /// <summary>Ток второй ступени (id 0x22).</summary>
        public Task<WriteResult> SetSecondaryCurrentAsync(float amps, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.SecondaryCurrent, amps, ct);

        /// <summary>Ограничение мощности (id 0x27).</summary>
        public Task<WriteResult> SetLimitPowerAsync(float watts, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.LimitPower, watts, ct);

        /// <summary>Коэффициент плавного пуска (id 0x26).</summary>
        public Task<WriteResult> SetSoftStartCoefficientAsync(float value, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.SoftStartCoefficient, value, ct);

        /// <summary>Имя устройства в эфире (id 0x1E). Формат записи — UTF-8 байты как есть
        /// (docs/PROTOCOL.md §3); живого захвата именно записи этого поля нет.</summary>
        public Task<WriteResult> SetBleNameAsync(string name, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.BleName, name, ct);

        /// <summary>Управление со встроенного экрана и кнопок прибора (id 0x23).</summary>
        public Task<WriteResult> SetButtonControlAsync(bool enabled, CancellationToken ct) =>
            _session.WriteAsync(ConfigFields.ButtonControl, enabled ? 1f : 0f, ct);
    }
}
