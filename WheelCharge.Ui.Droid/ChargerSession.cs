using WheelCharge.App.Charging;
using WheelCharge.App.Collections;
using WheelCharge.Protocol;
using WheelCharge.Ui.Droid.Logging;

namespace WheelCharge.Ui.Droid;

/// <summary>
/// Живые числа приложения: опрос раз в секунду, последние CONFIG/VALUES, кольцо точек графика,
/// события для экранов и счётчик видимых экранов. Ни одной строчки про BLE — связь добывает тот,
/// кто умеет (в бою <c>AppSession</c> поверх <c>HwscBleClient</c>, на стенде — выдумка), и
/// приносит сюда готовый <see cref="IChargerDevice"/> вызовом <see cref="Attach"/>.
/// </summary>
/// <remarks>
/// <para>
/// Раньше всё это жило в <c>WheelCharge.Droid/AppSession.cs</c> вместе с транспортом. Разведено
/// 13.08.2026 ради стенда: <b>копия этого цикла на стенде разошлась бы с боем молча</b> — и
/// разошлась бы ровно там, где больнее всего, в кормлении графика
/// (<see cref="AppendChartPoint"/> зовёт <see cref="ChargeEstimator"/>). Поэтому цикл один, а
/// прибор под ним — разный.
/// </para>
/// <para>
/// Сама реализует <see cref="IChargerDevice"/> и переадресует записи присоединённому прибору —
/// экранам не приходится плясать вокруг <c>null</c>: связи нет — вызов бросает, а
/// <see cref="Widgets.WriteFeedback.ExecuteAsync"/> читает любое исключение как «нет ответа»,
/// что и есть правда.
/// </para>
/// <para>
/// События могут прийти не из UI-потока — подписчик сам уходит в UI-поток, прежде чем трогать View.
/// </para>
/// </remarks>
public sealed class ChargerSession : IChargerDevice, IDisposable
{
    /// <summary>Как часто опрашивать прибор. Секунда — бой: чаще прибору незачем, а реже он рвёт
    /// линк от простоя. Стенд ставит меньше (прибора нет, ждать нечего) — <b>тот же цикл, просто
    /// быстрее тикает</b>, а не второй цикл рядом.</summary>
    public TimeSpan PollInterval { get; }

    /// <summary>Сколько точек показывает мини-график карточки на главном экране
    /// (TZ-main-screen.md §7) — окно последних секунд, не вся история буфера.</summary>
    private const int MiniChartWindow = 48;

    /// <summary>Кольцевой буфер точек графика зарядки — 1800 (30 минут при опросе раз в секунду):
    /// полноэкранному виду (<see cref="ChartPoints"/>) прежних 48 точек мало, а второго буфера
    /// заводить не за чем. ~32 байта на точку, меньше 60 КБ на всё.</summary>
    private readonly RingBuffer<ChartPoint> _chartPoints = new(1800);

    public UiHwscLog Log { get; }

    public ChargerSession(UiHwscLog? log = null, TimeSpan? pollInterval = null)
    {
        Log = log ?? new UiHwscLog();
        PollInterval = pollInterval ?? TimeSpan.FromSeconds(1);
    }

    // ------------------------------------------------------------- состояние связи

    private IChargerDevice? _device;

    /// <summary>Прибор на связи. <c>false</c> — либо ещё не подключались, либо связь оборвалась;
    /// разницу между этими двумя случаями знает экран, не сессия.</summary>
    public bool IsConnected => _device is not null;

    /// <summary>Адрес прибора — для шапки экрана. У стенда — выдуманный, того же вида. Переживает
    /// обрыв связи (см. <see cref="Detach"/>): адрес не перестаёт быть известным оттого, что связь
    /// упала, а по нему человек понимает, к какому прибору пытались подключиться.</summary>
    public string? DeviceAddress { get; private set; }

    /// <summary>Имя, показанное при поиске — второе звено отката для шапки (TZ §3), когда в CONFIG
    /// ещё не пришёл <c>BleName</c>.</summary>
    public string? DeviceName { get; private set; }

    /// <summary>Последние прочитанные CONFIG/VALUES — чтобы вновь показанный экран мог нарисовать
    /// что-то сразу, не дожидаясь следующего тика опроса.</summary>
    public HwscConfig? LastConfig { get; private set; }
    public HwscValues? LastValues { get; private set; }

    /// <summary>
    /// CONFIG, подтверждённый для <b>текущего</b> прибора — источник пределов (<c>MaxVoltage</c>,
    /// <c>MaxCurrentSingle</c>) для пометок «похоже, не примет» (владелец 14.08.2026).
    /// <see cref="LastConfig"/> нарочно переживает переподключение (показания не мигают), а
    /// пределы обязаны переспрашиваться при смене прибора: приборов много, диапазоны разные, и
    /// потолок прежнего к новому отношения не имеет.
    /// <para>
    /// <c>null</c> — пределы этого прибора ещё не подтверждены (только что подключились к
    /// <b>другому</b> адресу, первый CONFIG в рамках этого подключения не пришёл): пометки в этот
    /// миг молчат, а не красят по чужому числу. Подключение к тому же адресу, что был, пределы не
    /// сбрасывает — обрыв и переподключение к своему заряднику не должны гасить пометки на каждом
    /// круге (владелец 14.08.2026). Живёт в пределах запуска приложения — перезапуск начинает
    /// заново, сохранять между запусками не нужно: сосед мог смениться, а мы бы не узнали.
    /// </para>
    /// </summary>
    public HwscConfig? LimitsConfig { get; private set; }

    /// <summary>Имя прибора для шапки (TZ §3): <c>BleName</c> из CONFIG → имя со скана → честное
    /// «прибор», когда не пришло ни то ни другое. Один расчёт на все экраны — раньше каждый считал
    /// сам, и полноэкранный график звал прибор литералом «GULI Charger», не сверяясь с CONFIG.</summary>
    public string DisplayName
    {
        get
        {
            string? bleName = LastConfig?.S20;
            if (!string.IsNullOrEmpty(bleName)) return bleName!;
            if (!string.IsNullOrWhiteSpace(DeviceName)) return DeviceName!;
            return "прибор";
        }
    }

    /// <summary>Готовая строка шапки — общая для экранов с однострочной шапкой связи
    /// (полноэкранный график, показания, доп. уставки; главный экран рисует те же данные по своим
    /// отдельным View, но тем же <see cref="DisplayName"/>). Адрес показан в обоих состояниях —
    /// меняется только слово состояния, не сам факт «с каким прибором говорим».</summary>
    public string ConnectionHeaderText
    {
        get
        {
            string address = DeviceAddress?.ToUpperInvariant() ?? "—";
            return IsConnected ? $"● {DisplayName} — {address}" : $"○ {DisplayName} — {address} · связь потеряна";
        }
    }

    /// <summary>Момент первой точки графика в этой сессии — подпись «время сессии» у карточки
    /// графика (TZ §1, блок 4).</summary>
    public DateTimeOffset? ChartSessionStartedAt { get; private set; }

    /// <summary>Снимок ВСЕЙ истории буфера, от старой к новой — полноэкранный график. Копия, не
    /// ссылка на внутренний массив: рисующий экран не должен ловить гонку с опросом.</summary>
    public IReadOnlyList<ChartPoint> ChartPoints => _chartPoints.Snapshot();

    /// <summary>Последние <see cref="MiniChartWindow"/> точек — мини-график карточки главного
    /// экрана.</summary>
    public IReadOnlyList<ChartPoint> RecentChartPoints
    {
        get
        {
            var snapshot = _chartPoints.Snapshot();
            return snapshot.Length <= MiniChartWindow ? snapshot : snapshot[^MiniChartWindow..];
        }
    }

    /// <summary>Подключились/отключились — экраны перерисовывают себя по этому событию.</summary>
    public event Action? ConnectionChanged;

    /// <summary>Свежий CONFIG — раз в <see cref="PollInterval"/>, пока подключены.</summary>
    public event Action<HwscConfig>? ConfigUpdated;

    /// <summary>Свежая телеметрия VALUES — тем же тиком.</summary>
    public event Action<HwscValues>? ValuesUpdated;

    /// <summary>Связь есть: прибор добыт и готов отвечать. Кто и как его добыл — сессии не важно.</summary>
    public void Attach(IChargerDevice device, string? address, string? name)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        // Другой адрес (или его нет вовсе) — пределы прежнего прибора к новому отношения не
        // имеют, сбрасываем. Тот же адрес — обычное переподключение к своему заряднику, пределы
        // остаются известными и пометки не мигают (владелец 14.08.2026).
        if (!IsSameAddress(address, DeviceAddress)) LimitsConfig = null;
        DeviceAddress = address;
        if (!string.IsNullOrWhiteSpace(name)) DeviceName = name;
        UpdatePolling();   // опрос стартует, только если сейчас ещё и виден наш экран
        ConnectionChanged?.Invoke();
    }

    private static bool IsSameAddress(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Связь пропала — оборвалась сама либо человек ушёл по своей воле. Числа остаются
    /// последними известными (экран сам решает, как их пригасить), опрос глохнет.</summary>
    public void Detach()
    {
        if (_device is null) return;
        _device = null;
        StopPolling();
        ConnectionChanged?.Invoke();
    }

    // ------------------------------------------------------------- видимость экранов

    /// <summary>Сколько наших экранов сейчас видимы (счётчик, не флаг — при повороте старый ещё не
    /// остановился, а новый уже стартовал). Опрос идёт, только пока и подключены, и счётчик больше
    /// нуля: живые цифры в фоне никому не нужны, а дёргать прибор, пока никто не смотрит, — это
    /// то, что роняло связь по таймауту после ухода в фон (владелец 13.08.2026).</summary>
    private int _foregroundCount;

    public void EnterForeground()
    {
        _foregroundCount++;
        if (_foregroundCount == 1) UpdatePolling();
    }

    public void LeaveForeground()
    {
        _foregroundCount = Math.Max(0, _foregroundCount - 1);
        if (_foregroundCount == 0) UpdatePolling();
    }

    // ------------------------------------------------------------- опрос

    private CancellationTokenSource? _pollCts;

    private void UpdatePolling()
    {
        if (IsConnected && _foregroundCount > 0) StartPolling();
        else StopPolling();
    }

    private void StartPolling()
    {
        if (_pollCts is not null) return;
        _pollCts = new CancellationTokenSource();
        _ = PollLoopAsync(_pollCts.Token);
    }

    private void StopPolling()
    {
        _pollCts?.Cancel();
        _pollCts = null;
    }

    /// <summary>
    /// Внешний срез на одно чтение — с запасом над худшим случаем самой сессии протокола
    /// (таймаут + «осушение» после него), а не жёсткое число само по себе. Считаем от библиотеки:
    /// изменится <see cref="HwscSession.DefaultTimeout"/> — здесь чинить нечего.
    /// </summary>
    private static readonly TimeSpan ReadTimeout =
        HwscSession.DefaultTimeout + HwscSession.DefaultTimeout + TimeSpan.FromSeconds(2);

    /// <summary>
    /// Целиком CONFIG и VALUES раз в <see cref="PollInterval"/>. Побочная польза в бою — прибор
    /// рвёт связь после ~10 c простоя, и этот же опрос держит линк живым. Каждое чтение — своя
    /// попытка: сбой одного не должен гасить другое, и оба не должны ронять цикл целиком.
    /// </summary>
    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (_device is not { } device) break;   // отцепили посреди цикла

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(ReadTimeout);
                var config = await device.ReadConfigAsync(cts.Token);
                LastConfig = config;
                LimitsConfig = config;
                ConfigUpdated?.Invoke(config);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Log.Action("опрос CONFIG: " + ex.Message); }

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(ReadTimeout);
                var values = await device.ReadValuesAsync(cts.Token);
                LastValues = values;
                ValuesUpdated?.Invoke(values);
                AppendChartPoint(values);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Log.Action("опрос VALUES: " + ex.Message); }

            try { await Task.Delay(PollInterval, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>
    /// Одна точка графика на успешный опрос VALUES (TZ §7). Оценка заряда — чужая чистая функция
    /// (<see cref="ChargeEstimator"/>): здесь только собираем её входы и не решаем сами, когда
    /// возвращать <see langword="null"/> — это дело функции.
    /// </summary>
    private void AppendChartPoint(HwscValues values)
    {
        var config = LastConfig;
        float? setpointVoltage = ConfigValue.TryRead(ConfigFields.OutputVoltage, config);
        float? setpointCurrent = ConfigValue.TryRead(ConfigFields.OutputCurrent, config);
        float? percent = ChargeEstimator.EstimatePercent(values.OutputVoltage, setpointVoltage, values.OutputCurrent, setpointCurrent);

        ChartSessionStartedAt ??= DateTimeOffset.UtcNow;
        _chartPoints.Add(new ChartPoint(DateTimeOffset.UtcNow, values.OutputCurrent, values.OutputPower, percent));
    }

    public void Dispose() => StopPolling();

    // ------------------------------------------------------------- запись (переадресация прибору)

    private IChargerDevice Device => _device
        ?? throw new InvalidOperationException("ChargerSession: связи с прибором нет — записывать некуда");

    public Task<HwscConfig> ReadConfigAsync(CancellationToken ct) => Device.ReadConfigAsync(ct);
    public Task<HwscValues> ReadValuesAsync(CancellationToken ct) => Device.ReadValuesAsync(ct);
    public Task<WriteResult> SetOutputAsync(bool on, CancellationToken ct) => Device.SetOutputAsync(on, ct);
    /// <summary>
    /// Запись напряжения — <b>единственная дверь</b>, и она сама следит за питанием: меняем
    /// напряжение — выход сперва обесточивается (решение владельца 14.08.2026). Правило стоит
    /// здесь, а не в экранах: их уже трое, и четвёртый заведут не спросив.
    /// <para>
    /// Не удалось обесточить — напряжение <b>не пишется вовсе</b>, и наружу уходит именно этот
    /// отказ: тихо записать под нагрузкой хуже, чем не записать.
    /// </para>
    /// <para>
    /// Питание обратно не включается никогда, даже если его выключили мы: включение — осознанное
    /// действие человека у прибора.
    /// </para>
    /// </summary>
    public async Task<WriteResult> SetVoltageAsync(float volts, CancellationToken ct)
    {
        // Потолок прибора (ConfigFields.MaxVoltage) здесь НЕ проверяется — решает прибор, не мы
        // (владелец 14.08.2026, отменяет более раннюю версию этого метода, где превышение
        // обрывало запись до обращения к прибору). Значение уходит всегда; пометка «похоже, не
        // примет» — дело экрана при вводе (DeviceLimits.Exceeds, WriteFeedback.WatchDeviceLimit),
        // а не преграда здесь.
        float? setpoint = LastConfig is { } config ? ConfigValue.TryRead(ConfigFields.OutputVoltage, config) : null;
        if (PowerSafety.MustPowerOffBeforeVoltage(volts, setpoint, LastValues?.OutputOn))
        {
            var off = await Device.SetOutputAsync(false, ct);
            if (!off.Acked) return off;
        }

        return await Device.SetVoltageAsync(volts, ct);
    }
    public Task<WriteResult> SetCurrentAsync(float amps, CancellationToken ct) => Device.SetCurrentAsync(amps, ct);
    public Task<WriteResult> SetShutdownCurrentAsync(float amps, CancellationToken ct) => Device.SetShutdownCurrentAsync(amps, ct);
    public Task<WriteResult> SetAutoStopAsync(bool enabled, CancellationToken ct) => Device.SetAutoStopAsync(enabled, ct);
    public Task<WriteResult> SetPowerOffAtStartupAsync(bool enabled, CancellationToken ct) => Device.SetPowerOffAtStartupAsync(enabled, ct);
    public Task<WriteResult> SetTwoStageChargingEnabledAsync(bool enabled, CancellationToken ct) => Device.SetTwoStageChargingEnabledAsync(enabled, ct);
    public Task<WriteResult> SetSecondaryVoltageAsync(float volts, CancellationToken ct) => Device.SetSecondaryVoltageAsync(volts, ct);
    public Task<WriteResult> SetSecondaryCurrentAsync(float amps, CancellationToken ct) => Device.SetSecondaryCurrentAsync(amps, ct);
    public Task<WriteResult> SetLimitPowerAsync(float watts, CancellationToken ct) => Device.SetLimitPowerAsync(watts, ct);
    public Task<WriteResult> SetSoftStartCoefficientAsync(float value, CancellationToken ct) => Device.SetSoftStartCoefficientAsync(value, ct);
    public Task<WriteResult> SetBleNameAsync(string name, CancellationToken ct) => Device.SetBleNameAsync(name, ct);
    public Task<WriteResult> SetButtonControlAsync(bool enabled, CancellationToken ct) => Device.SetButtonControlAsync(enabled, ct);
}
