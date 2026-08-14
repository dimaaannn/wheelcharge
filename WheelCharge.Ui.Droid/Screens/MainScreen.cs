using System.Globalization;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using WheelCharge.App.Charging;
using WheelCharge.Protocol;
using WheelCharge.Ui.Droid.Presets;
using WheelCharge.Ui.Droid.Widgets;

namespace WheelCharge.Ui.Droid.Screens;

/// <summary>
/// Главный экран — приборная панель по макету владельца. Сам макет и ТЗ к нему в репозитории не
/// хранятся (убраны перед публикацией, см. <c>docs/APP-MAIN-PLAN.md</c>); раскладка §1 — шапка,
/// лента наборов, карточка «ПИТАНИЕ», график зарядки, плитки телеметрии, кнопки уставок, статус
/// записи, переход, кнопка питания.
/// <para>
/// <b>Не Activity.</b> Вёрстка и связка с событиями переехали сюда 13.08.2026, чтобы стенд
/// (<c>WheelCharge.Lab.Droid</c>) показывал этот самый код, а не похожую копию: копия разошлась бы
/// с боем молча, и стенд начал бы врать — ровно то, ради чего его и заводят. Всё, что осталось
/// снаружи, — жизненный цикл <c>Activity</c>, добыча связи и переходы (<see cref="IScreenHost"/>).
/// </para>
/// </summary>
public sealed class MainScreen
{
    // С запасом над худшим случаем самой сессии протокола (таймаут + «осушение» после него,
    // HwscSession.DefaultTimeout ×2) — иначе внешний срез обгонял бы внутренний и рвал обмен до
    // того, как сессия успевала сама записать «таймаут» и осушить канал.
    private static readonly TimeSpan WriteTimeout = HwscSession.DefaultTimeout + HwscSession.DefaultTimeout + TimeSpan.FromSeconds(2);

    private readonly Activity _activity;

    /// <summary>Хозяин окон экрана: диалог переживает свой экран, если его никто не держит
    /// (AGENTS.md, «у окна есть хозяин»). Один на экран — одновременно открыто не больше одного.</summary>
    private readonly OwnedWindow _windows = new();
    private readonly ChargerSession _session;
    private readonly IScreenHost _host;

    /// <summary>Хоть раз было подключение на памяти этого экрана — отличает «прибор пока не
    /// подключали вовсе» (приглашение на весь экран) от «подключали, связь оборвалась» (экран
    /// остаётся, цифры замирают — TZ §10). Явное «Отключиться» сбрасывает флаг: уход по своей воле
    /// возвращает к приглашению, а не к «связь потеряна».</summary>
    private bool _sawConnection;
    private bool _outputPending;

    private List<Preset> _presets;
    private readonly Dictionary<string, Button> _presetButtons = new();

    // ---- панели верхнего уровня ----
    private LinearLayout _disconnectedPanel = null!;
    private LinearLayout _connectedPanel = null!;
    private TextView _connectHint = null!;

    // ---- блок 1 — шапка связи ----
    private TextView _headerDot = null!;
    private TextView _headerName = null!;
    private TextView _headerMacState = null!;
    private Button _reconnectButton = null!;

    // ---- блок 2 — лента наборов ----
    private LinearLayout _presetsRow = null!;

    // ---- блок 3 — карточка «ПИТАНИЕ» ----
    private TextView _powerStateWord = null!;
    private TextView _voltagePairText = null!;
    private TextView _currentPairText = null!;
    private LinearLayout _chargeBarTrack = null!;
    private View _chargeBarFill = null!;
    private View _chargeBarEmpty = null!;
    private TextView _chargeCaption = null!;
    private TextView _powerFigure = null!;

    // ---- блок 4 — карточка графика ----
    private TextView _graphSessionTime = null!;
    private ChargeChartView _chart = null!;
    private TextView _legendCurrent = null!;
    private TextView _legendPower = null!;
    private TextView _legendCharge = null!;

    // ---- блок 5 — плитки телеметрии ----
    private TextView _tileCharged = null!;
    private TextView _tileTemperature = null!;
    private TextView _tileEfficiency = null!;
    private TextView _tileMainsVoltage = null!;
    private TextView _tileMainsCurrent = null!;
    private TextView _tileFrequency = null!;

    // ---- полоса сообщений — накладка под шапкой связи, не элемент разметки (план 1.1 §2.1) ----
    private MessageBar _messageBar = null!;

    // ---- блок 9 — кнопка питания ----
    private PowerHoldButton _powerButton = null!;

    public MainScreen(Activity activity, ChargerSession session, IScreenHost host)
    {
        _activity = activity;
        _session = session;
        _host = host;
        _presets = PresetStore.Load(activity);

        Root = BuildUi();
        RenderPresets();
    }

    /// <summary>Готовая иерархия View — вызывающий сам решает, отдать ли её в
    /// <c>SetContentView</c> (бой) или вложить в свою рамку (стенд).</summary>
    public View Root { get; }

    /// <summary>Экран стал виден: подписка на живые данные и опрос. Зовётся из <c>OnStart</c>.</summary>
    public void Attach()
    {
        _session.ConnectionChanged += OnConnectionChanged;
        _session.ConfigUpdated += OnConfigUpdated;
        _session.ValuesUpdated += OnValuesUpdated;
        _session.EnterForeground();
        RefreshConnectionState();
        RenderLiveData();
    }

    /// <summary>Экран скрылся — <c>OnStop</c>. Опрос глохнет, связь не рвётся: это разные вещи.</summary>
    public void Detach()
    {
        // Окна уходят вместе с экраном. Закрываем в OnStop, а не в OnDestroy: сюда приходят все
        // случаи смерти экрана (поворот, смена темы, уход в другое приложение), и ни одно окно не
        // остаётся висеть на окне активности. Цена — открытый диалог не переживает сворачивания
        // приложения; она честнее, чем утечка разметки за брошенным окном.
        _windows.Close();

        _session.LeaveForeground();
        _session.ConnectionChanged -= OnConnectionChanged;
        _session.ConfigUpdated -= OnConfigUpdated;
        _session.ValuesUpdated -= OnValuesUpdated;
    }

    /// <summary>Строка под кнопкой «Подключиться» на приглашении — ход автоподключения в бою
    /// (пустая строка прячет её). Экран сам подключением не занимается.</summary>
    public void ShowConnectHint(string? text)
    {
        _connectHint.Text = text ?? "";
        _connectHint.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
    }

    private void OnConnectionChanged() => _activity.RunOnUiThread(() =>
    {
        RefreshConnectionState();
        RenderLiveData();
    });

    private void OnConfigUpdated(HwscConfig _) => _activity.RunOnUiThread(RenderLiveData);
    private void OnValuesUpdated(HwscValues _) => _activity.RunOnUiThread(RenderLiveData);

    // ------------------------------------------------------------- состояние связи (TZ §1, §10)

    private void RefreshConnectionState()
    {
        bool connected = _session.IsConnected;
        if (connected) _sawConnection = true;
        bool showInvite = !connected && !_sawConnection;

        _disconnectedPanel.Visibility = showInvite ? ViewStates.Visible : ViewStates.Gone;
        _connectedPanel.Visibility = showInvite ? ViewStates.Gone : ViewStates.Visible;
        if (showInvite) return;

        _reconnectButton.Visibility = connected ? ViewStates.Gone : ViewStates.Visible;
        // Текст и действие кнопки — одно решение (IScreenHost.ReconnectAction, план 1.1 §1.3):
        // прибор известен и не отключались сами — «Подключиться заново» ведёт к нему же; иначе
        // «Подключиться» ведёт в поиск. Кнопка скрыта, пока connected, но текст держим свежим и
        // тогда — RefreshConnectionState зовётся и после «Отключиться», раньше, чем видимость
        // сменится в следующий раз.
        _reconnectButton.Text = _host.ReconnectAction == ReconnectAction.Reconnect ? "Подключиться заново" : "Подключиться";

        // Обрыв связи во время удержания кнопки питания — заливка гаснет ДО того, как ниже
        // выставится Enabled = false (TZ §5): иначе полузалитая кнопка молча замирала бы.
        if (!connected) _powerButton.CancelIfHolding();

        // Все элементы записи блокируются при обрыве (TZ §10) — нажатие не должно тихо зависнуть в
        // ожидании таймаута, которого не будет. Навигация (переходы на другие экраны) не входит.
        _powerButton.Enabled = connected;
        foreach (var b in _presetButtons.Values) b.Enabled = connected;
    }

    // ------------------------------------------------------------- живые данные (TZ §3, §4, §7)

    /// <summary>Перерисовать шапку/карточку питания/график/плитки/уставки из последних известных
    /// CONFIG/VALUES — не самого опроса: тот живёт в <see cref="ChargerSession"/> одним местом на
    /// всё приложение. Зовётся и по приходу новых данных, и по смене состояния связи.</summary>
    private void RenderLiveData()
    {
        bool fresh = _session.IsConnected;
        var config = _session.LastConfig;
        var values = _session.LastValues;

        RenderHeader(fresh);
        RenderPowerCard(config, values, fresh);
        RenderGraph(config);
        RenderTiles(values, fresh);
        RenderSetpointButtons(config);
        _powerButton.SetPowerOn(values?.OutputOn);
        RefreshPresetMatchMarks(config);
    }

    private void RenderHeader(bool fresh)
    {
        _headerName.Text = _session.DisplayName;

        string mac = _session.DeviceAddress?.ToUpperInvariant() ?? "—";
        string state = fresh ? "подключено" : "связь потеряна";
        _headerMacState.Text = $"{mac} · {state}";

        _headerDot.Text = fresh ? "●" : "○";
        _headerDot.SetTextColor(fresh ? ThemeColors.ConnectedGood(_activity) : ThemeColors.Muted(_activity));
        _headerMacState.SetTextColor(ThemeColors.Muted(_activity));
    }

    private void RenderPowerCard(HwscConfig? config, HwscValues? values, bool fresh)
    {
        var live = fresh ? ThemeColors.Live(_activity) : ThemeColors.Stale(_activity);

        _voltagePairText.Text = FormatPair(values?.OutputVoltage, config, ConfigFields.OutputVoltage, "V");
        _voltagePairText.SetTextColor(live);
        _currentPairText.Text = FormatPair(values?.OutputCurrent, config, ConfigFields.OutputCurrent, "A");
        _currentPairText.SetTextColor(live);

        if (values is null)
        {
            _powerStateWord.Text = "—";
            _powerStateWord.SetTextColor(ThemeColors.Muted(_activity));
        }
        else
        {
            _powerStateWord.Text = values.OutputOn ? "ВКЛЮЧЕНО" : "ВЫКЛЮЧЕНО";
            _powerStateWord.SetTextColor(values.OutputOn ? ThemeColors.ConnectedGood(_activity) : ThemeColors.Muted(_activity));
        }
        _powerStateWord.Alpha = fresh ? 1f : 0.6f;

        // Процент заряда — расчёт (WheelCharge.App.Charging.ChargeEstimator), не показание прибора.
        // null — не 0 %, «нечем посчитать» (TZ §7): полоса пустая, подпись без числа.
        float? setpointV = ConfigValue.TryRead(ConfigFields.OutputVoltage, config);
        float? setpointA = ConfigValue.TryRead(ConfigFields.OutputCurrent, config);
        float? percent = values is null
            ? null
            : ChargeEstimator.EstimatePercent(values.OutputVoltage, setpointV, values.OutputCurrent, setpointA);

        SetChargeBar(percent);
        _chargeCaption.Text = percent is { } p
            ? $"заряд ≈ {p.ToString("0", CultureInfo.InvariantCulture)} % · оценка"
            : "заряд — · оценка";

        _powerFigure.Text = values is null ? "" : $"{values.OutputPower.ToString("0", CultureInfo.InvariantCulture)} Вт";
    }

    private void SetChargeBar(float? percent)
    {
        float fraction = Math.Clamp((percent ?? 0f) / 100f, 0f, 1f);
        var fillParams = (LinearLayout.LayoutParams)_chargeBarFill.LayoutParameters!;
        var emptyParams = (LinearLayout.LayoutParams)_chargeBarEmpty.LayoutParameters!;
        // Нечем посчитать — полоса пустая целиком (вес заливки 0), а не «0 % от полного» — то же
        // самое правило «не показывать ложный ноль», что и у подписи рядом (TZ §7).
        fillParams.Weight = percent is null ? 0f : fraction;
        emptyParams.Weight = percent is null ? 1f : 1f - fraction;
        _chargeBarTrack.RequestLayout();
    }

    /// <summary>Пара «сейчас / задано» с единицей у самих чисел (владелец 14.08.2026):
    /// «77.90/100.80V». Единица стоит там, где глаз читает число, а не строкой ниже — подпись под
    /// парой осталась объяснять только, что за числа стоят рядом.</summary>
    private static string FormatPair(float? measured, HwscConfig? config, ConfigField field, string unit)
    {
        string measuredText = measured is { } m ? m.ToString("0.00", CultureInfo.InvariantCulture) : "—";
        string setpointText = ConfigValue.TryRead(field, config) is { } s ? s.ToString("0.00", CultureInfo.InvariantCulture) : "—";
        return $"{measuredText}/{setpointText}{unit}";
    }

    private void RenderGraph(HwscConfig? config)
    {
        // Окно мини-графика карточки, не вся история буфера (та — для полноэкранного вида,
        // владелец 13.08.2026 замечание 3).
        var points = _session.RecentChartPoints;
        _chart.SetData(points, ConfigValue.TryRead(ConfigFields.OutputCurrent, config));

        if (_session.ChartSessionStartedAt is { } started)
        {
            var elapsed = DateTimeOffset.UtcNow - started;
            _graphSessionTime.Text = $"{(int)elapsed.TotalHours} ч {elapsed.Minutes} мин";
        }
        else
        {
            _graphSessionTime.Text = "";
        }

        ChartLegend.Render(points, _legendCurrent, _legendPower, _legendCharge);
    }

    private void RenderTiles(HwscValues? values, bool fresh)
    {
        var live = fresh ? ThemeColors.Live(_activity) : ThemeColors.Stale(_activity);
        foreach (var tile in new[] { _tileCharged, _tileTemperature, _tileEfficiency, _tileMainsVoltage, _tileMainsCurrent, _tileFrequency })
            tile.SetTextColor(live);

        if (values is null)
        {
            _tileCharged.Text = "—";
            _tileTemperature.Text = "—";
            _tileEfficiency.Text = "—";
            _tileMainsVoltage.Text = "—";
            _tileMainsCurrent.Text = "—";
            _tileFrequency.Text = "—";
            return;
        }

        _tileCharged.Text = $"{values.ChargedAmpHours.ToString("0.00", CultureInfo.InvariantCulture)}\n{values.ChargedWattHours.ToString("0", CultureInfo.InvariantCulture)} Втч";
        _tileTemperature.Text = values.Temperature.ToString("0.0", CultureInfo.InvariantCulture);
        _tileEfficiency.Text = values.Efficiency.ToString("0.0", CultureInfo.InvariantCulture);
        _tileMainsVoltage.Text = values.InputVoltage.ToString("0.0", CultureInfo.InvariantCulture);
        _tileMainsCurrent.Text = values.InputCurrent.ToString("0.00", CultureInfo.InvariantCulture);
        _tileFrequency.Text = values.InputFrequency.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void RenderSetpointButtons(HwscConfig? config)
    {
        var color = ThemeColors.ChartCurrent(_activity);
    }

    private static string FormatField(ConfigField field, HwscConfig? config) =>
        config is null ? "—"
        : ConfigValue.TryRead(field, config) is { } v ? v.ToString("0.00", CultureInfo.InvariantCulture) : "?";

    // ------------------------------------------------------------- питание: удержание/тап (TZ §5)

    private void OnPowerHoldCompleted() => _ = ExecuteOutputAsync(true);
    private void OnPowerTapTriggered() => _ = ExecuteOutputAsync(false);
    private void OnPowerHoldCancelled() => WriteFeedback.ShowHoldCancelled(_messageBar);

    private async Task ExecuteOutputAsync(bool turnOn)
    {
        if (_outputPending) return;
        _outputPending = true;
        WriteFeedback.ShowPending(_messageBar, turnOn ? "включение питания…" : "отключение питания…");
        try
        {
            var outcome = await WriteFeedback.ExecuteAsync(ct => _session.SetOutputAsync(turnOn, ct), CancellationToken.None, WriteTimeout);
            WriteFeedback.ShowOutputOutcome(_messageBar, outcome, turnOn);
        }
        finally
        {
            _outputPending = false;
        }
    }

    // ------------------------------------------------------------- задание напряжения/тока (TZ §9)

    private void ShowBothSetpointsDialog()
    {
        var config = _session.LastConfig;
        float voltageNow = ConfigValue.TryRead(ConfigFields.OutputVoltage, config) ?? 0f;
        float currentNow = ConfigValue.TryRead(ConfigFields.OutputCurrent, config) ?? 0f;

        var container = ViewFactory.VerticalLayout(_activity);

        container.AddView(FieldCaption("Напряжение, В"));
        var voltageInput = new EditText(_activity)
        {
            InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned,
            Text = voltageNow.ToString("0.00", CultureInfo.InvariantCulture),
        };
        voltageInput.SetSelectAllOnFocus(true);
        container.AddView(voltageInput);

        container.AddView(FieldCaption("Ток, А"));
        var currentInput = new EditText(_activity)
        {
            InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned,
            Text = currentNow.ToString("0.00", CultureInfo.InvariantCulture),
        };
        currentInput.SetSelectAllOnFocus(true);
        container.AddView(currentInput);

        // Красное число — пометка «похоже, прибор не примет» (владелец 14.08.2026), не запрет:
        // предел берём из LimitsConfig (подтверждён для ТЕКУЩЕГО прибора, не унаследован от
        // прежнего при переподключении к другому), делегатом — он мог смениться, пока диалог
        // ещё открыт.
        var recheckVoltageLimit = WriteFeedback.WatchDeviceLimit(voltageInput,
            () => ConfigValue.TryRead(ConfigFields.MaxVoltage, _session.LimitsConfig));
        var recheckCurrentLimit = WriteFeedback.WatchDeviceLimit(currentInput,
            () => ConfigValue.TryRead(ConfigFields.MaxCurrentSingle, _session.LimitsConfig));
        void OnConfigUpdatedWhileOpen(HwscConfig _)
        {
            recheckVoltageLimit();
            recheckCurrentLimit();
        }
        _session.ConfigUpdated += OnConfigUpdatedWhileOpen;

        var dialog = _windows.Show(new AlertDialog.Builder(_activity)!
            .SetTitle("Уставки зарядки")!
            .SetView(container)!
            .SetNegativeButton("Отмена", (EventHandler<DialogClickEventArgs>)null!)!
            .SetPositiveButton("Записать", (_, _) => OnBothSetpointsConfirmed(voltageInput, currentInput, voltageNow, currentNow))!);
        dialog!.DismissEvent += (_, _) => _session.ConfigUpdated -= OnConfigUpdatedWhileOpen;
    }

    private async void OnBothSetpointsConfirmed(EditText voltageInput, EditText currentInput, float voltageWas, float currentWas)
    {
        if (!float.TryParse(voltageInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float voltage) ||
            !float.TryParse(currentInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float current))
        {
            WriteFeedback.ShowInputError(_messageBar);
            return;
        }

        const float unchanged = 0.005f;   // мельче сотой — то же число, набранное заново
        bool writeVoltage = MathF.Abs(voltage - voltageWas) > unchanged;
        bool writeCurrent = MathF.Abs(current - currentWas) > unchanged;
        if (!writeVoltage && !writeCurrent) return;   // нечего писать — и говорить не о чем

        bool willCutPower = writeVoltage && PowerSafety.MustPowerOffBeforeVoltage(
            voltage, voltageWas, _session.LastValues?.OutputOn);

        WriteFeedback.ShowPending(_messageBar, willCutPower ? "уставки: запись, питание гаснет…" : "уставки: запись…");

        var results = new List<(string Name, WriteOutcome Outcome)>();
        if (writeVoltage)
        {
            var outcome = await WriteFeedback.ExecuteAsync(ct => _session.SetVoltageAsync(voltage, ct), CancellationToken.None, WriteTimeout);
            results.Add(("напряжение", outcome));
        }
        if (writeCurrent)
        {
            var outcome = await WriteFeedback.ExecuteAsync(ct => _session.SetCurrentAsync(current, ct), CancellationToken.None, WriteTimeout);
            results.Add(("ток", outcome));
        }

        string text = WriteFeedback.SummarizeSetpoints(results);
        bool allOk = results.TrueForAll(r => r.Outcome == WriteOutcome.Accepted);
        // Питание гасится по одному предсказанию (willCutPower, до всякого обмена с прибором) —
        // запись напряжения теперь всегда доходит до прибора (ChargerSession больше не обрывает
        // её сама), поэтому «погасили» и «прибор отверг» не спорят: обе части могут быть правдой
        // разом, и фраза говорит обе.
        WriteFeedback.ShowSummary(_messageBar, willCutPower ? text + " · питание отключено" : text, allOk);
    }

    // ------------------------------------------------------------- быстрые наборы (TZ §8)

    /// <summary>
    /// Лента наборов (владелец 14.08.2026 — «кнопки должны быть одинаковыми и после клика не
    /// менять размер»). Три правила, каждое из-за увиденного на стенде:
    /// <list type="number">
    /// <item>Все кнопки одного размера — ширина и высота задаются здесь, а не содержимым: имя
    /// набора человек пишет сам, и «Ночью» рядом с «Sherman Max» перекашивали ряд.</item>
    /// <item>Размер не меняется после нажатия. Раньше под кнопкой появлялась своя строка исхода,
    /// и ряд подпрыгивал ровно в тот момент, когда человек смотрит на прибор, а не на экран.
    /// Исход теперь пишется в общую строку состояния — ту же, что у остальных записей.</item>
    /// <item>Кнопки «+» нет: добавление живёт в «Правке» вместе с изменением и удалением —
    /// одна дверь ко всем действиям над наборами, а не отдельная кнопка под каждое.</item>
    /// </list>
    /// </summary>
    private void RenderPresets()
    {
        _presetsRow.RemoveAllViews();
        _presetButtons.Clear();

        // Правка наборов живёт в меню «⋮», а не здесь: в ряду с наборами она смотрелась таким же
        // набором, каким не является — нажатие одной кнопки задаёт уставки прибору, нажатие
        // соседней открывает диалог. Одинаковый вид у разного действия и есть та «кривизна»
        // (владелец 14.08.2026). Ряд теперь однороден: в нём только наборы.
        var pending = new List<View>();
        foreach (var preset in _presets)
        {
            var button = ViewFactory.ChipButton(_activity, FormatPresetLabel(preset, _session.LastConfig));
            // Ярлык, а не карточка (владелец 14.08.2026: «слишком большие»): одно имя в одну
            // строку. Числа с ярлыка сняты сознательно — они всё равно стоят крупно в карточке
            // питания сразу под наборами («сейчас / задано»), а на ярлыке лишь резались; какой
            // набор сейчас в приборе, показывает галочка, а что именно в нём записано — долгий тап.
            button.SetSingleLine(true);
            button.Ellipsize = TextUtils.TruncateAt.End;
            button.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
            button.Enabled = _session.IsConnected;
            button.Click += (_, _) => _ = ApplyPresetAsync(preset);
            // Правка — долгим тапом по самому набору (владелец 14.08.2026): короткий тап задаёт
            // уставки прибору, долгий открывает набор на правку. Отдельной кнопки правки нет и не
            // нужно — жест тот же, каким правятся плитки в WheelTalk, и рука его уже знает.
            button.LongClick += (_, e) => { e.Handled = true; ShowPresetEditorDialog(preset); };
            _presetButtons[preset.Id] = button;
            pending.Add(button);

            if (pending.Count == PresetsPerRow) { AddPresetRow(pending); pending.Clear(); }
        }

        // Неполный последний ряд добивается пустыми местами, иначе одинокий набор растянулся бы
        // на всю ширину и перестал быть похож на своих соседей сверху.
        if (pending.Count > 0)
        {
            while (pending.Count < PresetsPerRow) pending.Add(new View(_activity));
            AddPresetRow(pending);
        }

        // Тот же проход, что и по каждому тику CONFIG — сразу после пересборки кнопок предел
        // может быть уже известен (LimitsConfig пережил переподключение к тому же прибору).
        RefreshPresetMatchMarks(_session.LastConfig);
    }

    /// <summary>Сколько наборов в ряду. Три: строка стала одна и короче («Sherman · 100.8/5.0»),
    /// и на трети экрана она читается — а ряд занимает вдвое меньше высоты, чем прежние карточки
    /// в две строки.</summary>
    private const int PresetsPerRow = 3;

    private void AddPresetRow(List<View> cells)
    {
        var row = ViewFactory.EqualRow(_activity, 8, [.. cells]);
        var lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, (int)ViewFactory.Dp(_activity, 38));
        lp.SetMargins(0, 0, 0, (int)ViewFactory.Dp(_activity, 6));
        row.LayoutParameters = lp;
        _presetsRow.AddView(row);
    }

    /// <summary>
    /// Лёгкое обновление — галочка совпадения и пометка «похоже, не примет» (владелец 14.08.2026),
    /// без пересборки View (та развалила бы сводку применения, если бы звалась на каждый тик
    /// опроса). Оба знака зависят от CONFIG и потому считаются одним проходом, а не двумя.
    /// </summary>
    private void RefreshPresetMatchMarks(HwscConfig? config)
    {
        var limits = _session.LimitsConfig;   // не config: пределы — только для ТЕКУЩЕГО прибора
        foreach (var preset in _presets)
        {
            if (!_presetButtons.TryGetValue(preset.Id, out var button)) continue;
            button.Text = FormatPresetLabel(preset, config);
            ApplyLimitTint(button, limits is not null && ExceedsDeviceLimits(preset, limits));
        }
    }

    /// <summary>Хотя бы одно значение набора выходит за предел, о котором сообщил прибор
    /// (<c>MaxVoltage</c>/<c>MaxCurrentSingle</c>) — то же доменное знание, что красит поле в
    /// диалоге уставок (<see cref="DeviceLimits"/>), здесь применённое к обеим уставкам набора
    /// разом.</summary>
    private static bool ExceedsDeviceLimits(Preset preset, HwscConfig limits)
    {
        bool voltageBad = preset.Voltage is { } v && DeviceLimits.Exceeds(v, ConfigValue.TryRead(ConfigFields.MaxVoltage, limits));
        bool currentBad = preset.Current is { } a && DeviceLimits.Exceeds(a, ConfigValue.TryRead(ConfigFields.MaxCurrentSingle, limits));
        return voltageBad || currentBad;
    }

    /// <summary>Красноватый оттенок ярлыка, не заливка (владелец 14.08.2026): лёгкая прозрачная
    /// подложка цвета роли <see cref="ThemeColors.Warn"/> поверх обычного фона чипа — нажатие
    /// набор не блокирует, пометка только предупреждает.</summary>
    private void ApplyLimitTint(Button chip, bool exceedsLimit)
    {
        if (chip.Background is not GradientDrawable bg) return;
        if (!exceedsLimit) { bg.SetColor(ViewFactory.CardBackground); return; }
        Color warn = ThemeColors.Warn(_activity);
        bg.SetColor(Color.Argb(0x50, warn.R, warn.G, warn.B));
    }

    /// <summary>
    /// Подпись ярлыка: галочка совпадения с прибором и имя набора — и ничего больше.
    /// <para>
    /// Числа с ярлыка сняты (владелец 14.08.2026: «слишком большие»). Они не потерялись: то, что
    /// сейчас в приборе, крупно стоит в карточке «ПИТАНИЕ» прямо под наборами, а что записано в
    /// самом наборе — показывает долгий тап. На ярлыке они лишь резались кромкой кнопки, и вместо
    /// пары чисел человек видел огрызок вроде «100.8/1…», которому верить нельзя.
    /// </para>
    /// </summary>
    private static string FormatPresetLabel(Preset preset, HwscConfig? config)
    {
        string mark = config is not null && Matches(preset, config) ? "✓ " : "";
        return $"{mark}{preset.Name}";
    }

    private static bool Matches(Preset preset, HwscConfig config)
    {
        const float tolerance = 0.05f;
        bool voltageOk = preset.Voltage is not { } v || (ConfigValue.TryRead(ConfigFields.OutputVoltage, config) is { } cv && MathF.Abs(v - cv) <= tolerance);
        bool currentOk = preset.Current is not { } a || (ConfigValue.TryRead(ConfigFields.OutputCurrent, config) is { } ca && MathF.Abs(a - ca) <= tolerance);
        return voltageOk && currentOk;
    }

    /// <summary>Применение — две записи подряд, не одна операция (TZ §8): каждая пара считается
    /// отдельно, обрыв связи ровно посреди пары — обычное дело, не редкий случай.</summary>
    private async Task ApplyPresetAsync(Preset preset)
    {
        if (!_session.IsConnected) return; // кнопка и так недоступна при обрыве — подстраховка на гонку

        // Питание гасить самим не нужно: этим занимается сама запись напряжения
        // (ChargerSession.SetVoltageAsync) — правило живёт там, чтобы его нельзя было обойти ни
        // отсюда, ни с любого другого экрана. Здесь остаётся сказать человеку, что случится:
        // ток пишется на ходу, а смена напряжения обесточит прибор.
        bool willCutPower = preset.Voltage is { } wanted && PowerSafety.MustPowerOffBeforeVoltage(
            wanted, ConfigValue.TryRead(ConfigFields.OutputVoltage, _session.LastConfig), _session.LastValues?.OutputOn);

        WriteFeedback.ShowPending(_messageBar, willCutPower ? "применение набора, питание гаснет…" : "применение набора…");

        var results = new List<(string Name, WriteOutcome Outcome)>();
        foreach (var setpoint in preset.Setpoints)
        {
            WriteOutcome outcome;
            switch (setpoint.FieldId)
            {
                case ConfigIds.OutputVoltage:
                    outcome = await WriteFeedback.ExecuteAsync(ct => _session.SetVoltageAsync(setpoint.Value, ct), CancellationToken.None, WriteTimeout);
                    results.Add(("напряжение", outcome));
                    break;
                case ConfigIds.OutputCurrent:
                    outcome = await WriteFeedback.ExecuteAsync(ct => _session.SetCurrentAsync(setpoint.Value, ct), CancellationToken.None, WriteTimeout);
                    results.Add(("ток", outcome));
                    break;
                default:
                    continue; // будущие пары набора — общий API их пока не пишет отсюда
            }
        }

        string text = WriteFeedback.SummarizePreset(preset.Name, results);
        bool allOk = results.Count > 0 && results.TrueForAll(r => r.Outcome == WriteOutcome.Accepted);
        // Про обесточивание говорим тогда, когда оно случилось: человек ушёл от прибора с мыслью
        // «набор применён», а прибор стоит выключенным — узнать об этом он должен здесь, а не по
        // остывшему колесу. Сменили один ток — прибор работает, и пугать нечем. «Погасили» и
        // «прибор отверг» не спорят: запись напряжения доходит до прибора всегда, значит обе
        // части могут быть правдой разом — фраза говорит обе.
        WriteFeedback.ShowSummary(_messageBar, willCutPower ? text + " · питание отключено" : text, allOk);
    }

    private void ShowPresetEditorDialog(Preset? existing)
    {
        var container = ViewFactory.VerticalLayout(_activity);

        // Шаблон колеса — необязательный ярлык поверх ручного ввода (задача владельца): выбор из
        // списка подставляет числа в поля ниже, но не подменяет их — правка остаётся руками, как
        // и раньше, если оставить «вручную» или тронуть подставленное значение самому.
        string[] templateNames = ["вручную", .. WheelTemplates.DisplayNames()];
        var templateSpinner = new Spinner(_activity);
        var templateAdapter = new ArrayAdapter<string>(_activity, Android.Resource.Layout.SimpleSpinnerItem, templateNames);
        templateAdapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        templateSpinner.Adapter = templateAdapter;
        container.AddView(templateSpinner);

        var nameInput = new EditText(_activity) { Hint = "имя набора", Text = existing?.Name ?? "" };
        container.AddView(nameInput);

        var config = _session.LastConfig;
        float defaultVoltage = existing?.Voltage ?? ConfigValue.TryRead(ConfigFields.OutputVoltage, config) ?? 0f;
        float defaultCurrent = existing?.Current ?? ConfigValue.TryRead(ConfigFields.OutputCurrent, config) ?? 0f;

        // Подпись стоит НАД полем, а не подсказкой внутри: Hint пропадает с первым же введённым
        // знаком, и оба поля становятся голыми числами — вольты и амперы, различимые только по
        // порядку следования. Цена ошибки здесь не косметическая: не та цифра уходит в прибор.
        container.AddView(FieldCaption("Напряжение, В"));
        var voltageInput = new EditText(_activity)
        {
            Hint = "напряжение, В",
            InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned,
            Text = defaultVoltage.ToString("0.00", CultureInfo.InvariantCulture),
        };
        container.AddView(voltageInput);

        // Имя, подставленное шаблоном последним — свою правку затирать нельзя, а повторный выбор
        // (или выбор другого шаблона) можно: раз здесь всё ещё то, что подставил шаблон, значит
        // человек его не трогал.
        string? nameFromTemplate = null;
        templateSpinner.ItemSelected += (_, e) =>
        {
            if (e.Position == 0) return; // «вручную» — ничего не меняет
            var template = WheelTemplates.All[e.Position - 1];
            voltageInput.Text = template.FullVolts.ToString("0.00", CultureInfo.InvariantCulture);

            string currentName = nameInput.Text ?? "";
            if (string.IsNullOrWhiteSpace(currentName) || currentName == nameFromTemplate)
            {
                nameFromTemplate = WheelTemplates.PresetName(template);
                nameInput.Text = nameFromTemplate;
            }
        };

        container.AddView(FieldCaption("Ток, А"));
        var currentInput = new EditText(_activity)
        {
            Hint = "ток, А",
            InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned,
            Text = defaultCurrent.ToString("0.00", CultureInfo.InvariantCulture),
        };
        container.AddView(currentInput);

        var builder = new AlertDialog.Builder(_activity)!
            .SetTitle(existing is null ? "Новый набор" : "Правка набора")!
            .SetView(container)!
            .SetNegativeButton("Отмена", (EventHandler<DialogClickEventArgs>)null!)!
            .SetPositiveButton("Сохранить", (_, _) => SavePreset(existing, nameInput.Text, voltageInput.Text, currentInput.Text))!;
        if (existing is not null)
            builder.SetNeutralButton("Удалить", (_, _) => DeletePreset(existing));
        _windows.Show(builder);
    }

    /// <summary>Подпись над полем ввода диалога — постоянная, в отличие от <c>Hint</c>: тот
    /// исчезает, как только в поле появляется знак, и величина остаётся безымянным числом.</summary>
    private TextView FieldCaption(string text)
    {
        var tv = ViewFactory.Label(_activity, text, 11);
        tv.SetTextColor(ThemeColors.Muted(_activity));
        return tv;
    }

    private void SavePreset(Preset? existing, string? name, string? voltageText, string? currentText)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!float.TryParse(voltageText, NumberStyles.Float, CultureInfo.InvariantCulture, out float voltage)) return;
        if (!float.TryParse(currentText, NumberStyles.Float, CultureInfo.InvariantCulture, out float current)) return;

        var setpoints = new List<PresetSetpoint> { new(ConfigIds.OutputVoltage, voltage), new(ConfigIds.OutputCurrent, current) };
        var preset = new Preset(existing?.Id ?? PresetStore.NewId(), name.Trim(), setpoints);

        _presets.RemoveAll(p => p.Id == preset.Id);
        _presets.Add(preset);
        PresetStore.Save(_activity, _presets);
        RenderPresets();
    }

    private void DeletePreset(Preset existing)
    {
        _presets.RemoveAll(p => p.Id == existing.Id);
        PresetStore.Save(_activity, _presets);
        RenderPresets();
    }

    /// <summary>Наборы переписали снаружи (стенд подсовывает свои при первом запуске) — перечитать
    /// и пересобрать ленту.</summary>
    public void ReloadPresets()
    {
        _presets = PresetStore.Load(_activity);
        RenderPresets();
    }

    // ------------------------------------------------------------- меню «⋮» (TZ §11)

    private void OnMenuClicked()
    {
        // Всё, что уводит с главного экрана, живёт здесь (владелец 14.08.2026): прежняя строка
        // «Ещё уставки · показания · лог» внизу занимала место под кнопкой питания и звалась
        // телеграфно. Имена теперь полные — пункт меню читают один раз и должны понять с первого.
        //
        // «Новый набор» — единственное, чего долгим тапом не сделать: тапать не по чему, пока
        // набора нет. Правка и удаление живут долгим тапом по самому набору.
        string[] items = ["Настройки прибора", "Показания прибора", "Журнал обмена", "Новый набор", "Поиск устройств", "Отключиться"];
        _windows.Show(new AlertDialog.Builder(_activity)!
            .SetItems(items, (_, e) =>
            {
                switch (e.Which)
                {
                    case 0: _host.OpenMoreSetpoints(); break;
                    case 1: _host.OpenReadings(); break;
                    case 2: _host.OpenLog(); break;
                    case 3: ShowPresetEditorDialog(null); break;
                    // Поиск — отдельным пунктом: он нужен, только когда меняют прибор, а не когда
                    // возвращаются к своему (владелец 14.08.2026).
                    case 4: _host.OpenConnection(); break;
                    default: OnDisconnectClicked(); break;
                }
            })!);
    }

    private void OnDisconnectClicked()
    {
        // Явный уход — не «связь потеряна»: следующий показ экрана обязан быть приглашением,
        // не полосой «Подключиться заново» поверх замерших чисел чужой уже закрытой сессии.
        _sawConnection = false;
        _host.Disconnect();
    }

    // ------------------------------------------------------------- построение экрана (TZ §1)

    private View BuildUi()
    {
        var content = ViewFactory.VerticalLayout(_activity);

        // ---- не подключено вовсе ----
        _disconnectedPanel = ViewFactory.Column(_activity);
        _disconnectedPanel.AddView(ViewFactory.Label(_activity, "не подключено"));
        var connectButton = ViewFactory.ActionButton(_activity, "Подключиться");
        connectButton.Click += (_, _) => _host.OpenConnection();
        _disconnectedPanel.AddView(connectButton);
        _connectHint = ViewFactory.Label(_activity, "");
        _connectHint.Visibility = ViewStates.Gone;
        _disconnectedPanel.AddView(_connectHint);
        content.AddView(_disconnectedPanel);

        // ---- подключено (или подключали и связь потеряна — TZ §10) ----
        _connectedPanel = ViewFactory.Column(_activity);

        var header = BuildHeader();
        _connectedPanel.AddView(header);

        // Наборы — сеткой по два в ряд, а не прокручиваемой лентой (владелец 14.08.2026:
        // «кнопки опять кривые»). Прокрутка резала последнюю кнопку кромкой экрана, и ровный
        // ряд выглядел рваным именно из-за обрезка. Сетка тех же долей, что у плиток: сколько
        // наборов ни заведи, все целые и одной ширины.
        _presetsRow = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        // Отступ сверху заметнее прочих (владелец 14.08.2026): ярлыки наборов — не продолжение
        // шапки, а отдельная полка, и без воздуха над ней они читались как вторая строка адреса.
        var presetsLp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, LinearLayout.LayoutParams.WrapContent);
        presetsLp.SetMargins(0, (int)ViewFactory.Dp(_activity, 14), 0, 0);
        _presetsRow.LayoutParameters = presetsLp;
        _connectedPanel.AddView(_presetsRow);

        _connectedPanel.AddView(BuildPowerCard());
        _connectedPanel.AddView(BuildGraphCard());
        _connectedPanel.AddView(BuildTiles());

        content.AddView(_connectedPanel);

        // Кнопка питания прибита к нижней кромке и не уезжает с прокруткой (владелец 14.08.2026):
        // это единственное действие, ради которого к телефону тянутся не глядя, и искать его
        // прокруткой у розетки — плохая шутка.
        var scroll = new ScrollView(_activity)
        {
            LayoutParameters = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent),
        };
        scroll.AddView(content);

        var bottom = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        bottom.LayoutParameters = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom);

        var pinned = BuildPowerButton();
        pinned.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, (int)ViewFactory.Dp(_activity, 58));
        bottom.AddView(pinned);

        var root = new FrameLayout(_activity);
        root.AddView(scroll);
        root.AddView(bottom);

        // Полоса сообщений — накладка НАД содержимым, добавлена в root последней (план 1.1 §2.1):
        // урок WheelTalk назван предостережением — элемент в разметке сжимал экран под собой при
        // появлении, у нас та же беда раньше жила здесь в нижнем варианте. Живёт под шапкой связи —
        // отступ меряется РЕАЛЬНЫМ положением шапки на экране (не паддингом самой полосы: тот
        // красится её фоном и раздувает на весь инсет — тот же капкан).
        _messageBar = new MessageBar(_activity)
        {
            LayoutParameters = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top),
        };
        header.LayoutChange += (_, _) =>
        {
            var headerPos = new int[2];
            header.GetLocationInWindow(headerPos);
            var rootPos = new int[2];
            root.GetLocationInWindow(rootPos);
            _messageBar.TopOffset = headerPos[1] + header.Height - rootPos[1];
        };
        root.AddView(_messageBar);

        // Запас снизу считается ОТ САМОЙ КНОПКИ, а не числом «примерно с кнопку»: высота у неё
        // задана в dp, но полей и инсетов вокруг она не знает, а разойтись им ничего не мешает.
        // Без запаса последняя карточка навсегда остаётся наполовину под кнопкой — прокрутка
        // доходит до конца, а конца не видно.
        bottom.LayoutChange += (_, e) =>
        {
            int need = bottom.Height + (int)ViewFactory.Dp(_activity, 8);
            if (scroll.PaddingBottom != need)
                scroll.SetPadding(scroll.PaddingLeft, scroll.PaddingTop, scroll.PaddingRight, need);
        };

        return root;
    }

    // ---- блок 1 ----
    private View BuildHeader()
    {
        var row = ViewFactory.HorizontalLayout(_activity);

        _headerDot = new TextView(_activity) { Text = "○", TextSize = 16 };
        _headerDot.SetPadding(0, 0, 16, 0);
        row.AddView(_headerDot);

        var namesColumn = ViewFactory.Column(_activity);
        namesColumn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        _headerName = ViewFactory.Label(_activity, "…", 14);
        namesColumn.AddView(_headerName);
        _headerMacState = new TextView(_activity) { Text = "—", TextSize = 10.5f };
        _headerMacState.SetSingleLine(true);
        _headerMacState.Ellipsize = TextUtils.TruncateAt.End;
        namesColumn.AddView(_headerMacState);
        row.AddView(namesColumn);

        var menuButton = ViewFactory.ActionButton(_activity, "⋮");
        menuButton.Click += (_, _) => OnMenuClicked();
        row.AddView(menuButton);

        var header = ViewFactory.Column(_activity);
        header.AddView(row);
        _reconnectButton = ViewFactory.ActionButton(_activity, "Подключиться заново");
        // К тому же прибору, а не в список: связь потеряли, прибор никуда не делся.
        _reconnectButton.Click += (_, _) => _host.Reconnect();
        _reconnectButton.Visibility = ViewStates.Gone;
        header.AddView(_reconnectButton);
        return header;
    }

    // ---- блок 3 ----
    private View BuildPowerCard()
    {
        var card = ViewFactory.Card(_activity);

        // Тап по карточке открывает уставки обе разом (владелец 14.08.2026). Смотрят сюда чаще
        // всего — здесь стоят и «сейчас», и «задано», — и палец идёт туда же, где глаз: искать
        // отдельные кнопки ниже незачем. Кнопки уставок при этом остаются: они называют, что
        // именно правится, а карточка — короткий путь для того, кто и так знает.
        card.Clickable = true;
        card.Focusable = true;
        card.Click += (_, _) => { if (_session.IsConnected) ShowBothSetpointsDialog(); };

        var titleRow = ViewFactory.HorizontalLayout(_activity);
        var title = ViewFactory.Label(_activity, "ПИТАНИЕ", 12);
        title.SetTypeface(title.Typeface, TypefaceStyle.Bold);
        title.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleRow.AddView(title);
        _powerStateWord = ViewFactory.Label(_activity, "—", 12);
        _powerStateWord.SetTypeface(_powerStateWord.Typeface, TypefaceStyle.Bold);
        titleRow.AddView(_powerStateWord);
        card.AddView(titleRow);

        var valuesRow = ViewFactory.HorizontalLayout(_activity);
        _voltagePairText = ViewFactory.BigStat(_activity, "— / —");
        _voltagePairText.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        valuesRow.AddView(_voltagePairText);
        _currentPairText = ViewFactory.BigStat(_activity, "— / —");
        // Ток — к правому краю, напряжение к левому (владелец 14.08.2026): пара чисел на каждой
        // стороне читается как столбец, а не как одна длинная строка посередине.
        _currentPairText.Gravity = GravityFlags.Right;
        _currentPairText.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        valuesRow.AddView(_currentPairText);
        card.AddView(valuesRow);

        var captionsRow = ViewFactory.HorizontalLayout(_activity);
        var voltageCaption = ViewFactory.Label(_activity, "измерено / уставка", 10.5f);
        voltageCaption.SetTextColor(ThemeColors.Muted(_activity));
        voltageCaption.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        captionsRow.AddView(voltageCaption);
        var currentCaption = ViewFactory.Label(_activity, "измерено / уставка", 10.5f);
        currentCaption.SetTextColor(ThemeColors.Muted(_activity));
        currentCaption.Gravity = GravityFlags.Right;
        currentCaption.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        captionsRow.AddView(currentCaption);
        card.AddView(captionsRow);

        // Полоса заряда — два веса в одной строке, трек rgba(255,255,255,.09), заливка Good.
        _chargeBarTrack = ViewFactory.HorizontalLayout(_activity);
        _chargeBarTrack.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, (int)ViewFactory.Dp(_activity, 6));
        _chargeBarFill = new View(_activity) { LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 0f) };
        _chargeBarFill.SetBackgroundColor(ThemeColors.Good(_activity));
        _chargeBarTrack.AddView(_chargeBarFill);
        _chargeBarEmpty = new View(_activity) { LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f) };
        _chargeBarEmpty.SetBackgroundColor(Color.Argb(23, 255, 255, 255)); // rgba(255,255,255,.09)
        _chargeBarTrack.AddView(_chargeBarEmpty);
        card.AddView(_chargeBarTrack);

        var footerRow = ViewFactory.HorizontalLayout(_activity);
        _chargeCaption = ViewFactory.Label(_activity, "заряд — · оценка", 11);
        _chargeCaption.SetTextColor(ThemeColors.Muted(_activity));
        _chargeCaption.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        footerRow.AddView(_chargeCaption);
        _powerFigure = ViewFactory.Label(_activity, "", 11);
        _powerFigure.SetTextColor(ThemeColors.Muted(_activity));
        footerRow.AddView(_powerFigure);
        card.AddView(footerRow);

        return card;
    }

    // ---- блок 4 ----
    private View BuildGraphCard()
    {
        var card = ViewFactory.Card(_activity);

        var titleRow = ViewFactory.HorizontalLayout(_activity);
        var title = ViewFactory.Label(_activity, "График зарядки", 14);
        title.SetTypeface(title.Typeface, TypefaceStyle.Bold);
        title.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleRow.AddView(title);
        _graphSessionTime = ViewFactory.Label(_activity, "", 11);
        _graphSessionTime.SetTextColor(ThemeColors.Muted(_activity));
        titleRow.AddView(_graphSessionTime);
        card.AddView(titleRow);

        _chart = new ChargeChartView(_activity)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, (int)ViewFactory.Dp(_activity, 120)),
        };
        card.AddView(_chart);

        card.AddView(ChartLegend.Build(_activity, 10.5f, out _legendCurrent, out _legendPower, out _legendCharge));

        return card;
    }

    // ---- блок 5 ----
    private View BuildTiles()
    {
        // Обычный LinearLayout, не ViewFactory.VerticalLayout — тот заводит СВОИ поля от края
        // (§16dp), которые здесь удвоили бы отступ панели: сетка плиток обязана начинаться и
        // заканчиваться там же, где карточки графика/питания выше (владелец 13.08.2026,
        // замечание 2 — «плитки не выровнены»).
        var grid = new LinearLayout(_activity) { Orientation = Orientation.Vertical };

        grid.AddView(ViewFactory.EqualRow(_activity, 8,
            BuildTile("Заряжено", "А·ч · Вт·ч", out _tileCharged),
            BuildTile("Температура", "°C", out _tileTemperature),
            BuildTile("КПД", "%", out _tileEfficiency)));

        grid.AddView(ViewFactory.EqualRow(_activity, 8,
            BuildTile("Сеть", "В", out _tileMainsVoltage),
            BuildTile("Ток сети", "А", out _tileMainsCurrent),
            BuildTile("Частота", "Гц", out _tileFrequency)));

        return grid;
    }

    /// <summary>Плитка телеметрии — тап открывает полноэкранный график (владелец 13.08.2026,
    /// замечание 3). Ширину/зазор в ряду проставляет <see cref="ViewFactory.EqualRow"/> —
    /// здесь карточка отдаётся с исходными отступами <see cref="ViewFactory.Card"/> нетронутыми,
    /// без ручного веса: раньше LayoutParameters переписывались целиком и стирали верх/низ-поля
    /// самой карточки — тот и был корень «неровных» плиток, не сама сетка.</summary>
    private View BuildTile(string label, string unit, out TextView valueView)
    {
        var card = ViewFactory.Card(_activity, 12f);
        card.Clickable = true;
        card.Focusable = true;
        card.Click += (_, _) => _host.OpenChart();

        // Одинаковая высота у всех плиток ряда (владелец 13.08.2026: «таблички другого размера»).
        // Плитки живут в ряду с равными долями ширины, но высоту им до сих пор задавало
        // содержимое — у кого подпись переносилась или значений было два, тот вырастал, и ряд
        // стоял ступенькой. Высота теперь общая, а длинное значение ужимается кеглем (ниже).
        card.SetMinimumHeight((int)ViewFactory.Dp(_activity, 92));

        var labelView = ViewFactory.Label(_activity, label, 11);
        labelView.SetTextColor(ThemeColors.Muted(_activity));
        labelView.SetSingleLine(true);
        labelView.Ellipsize = TextUtils.TruncateAt.End;
        card.AddView(labelView);

        valueView = ViewFactory.BigStat(_activity, "—");
        // Число в одну строку, кегль подбирается под ширину плитки: перенос числа на вторую
        // строку — это и есть та самая разная высота, только изнутри. Пол 12sp — ниже число
        // перестаёт читаться на вытянутой руке, ради чего плитки и существуют.
        valueView.SetSingleLine(true);
        valueView.SetAutoSizeTextTypeUniformWithConfiguration(9, 22, 1, (int)Android.Util.ComplexUnitType.Sp);
        card.AddView(valueView);
        var unitView = ViewFactory.Label(_activity, unit, 10.5f);
        unitView.SetTextColor(ThemeColors.Muted(_activity));
        card.AddView(unitView);

        return card;
    }

    // ---- блок 9 ----
    private PowerHoldButton BuildPowerButton()
    {
        _powerButton = new PowerHoldButton(_activity);
        _powerButton.HoldCompleted += OnPowerHoldCompleted;
        _powerButton.TapTriggered += OnPowerTapTriggered;
        _powerButton.HoldCancelled += OnPowerHoldCancelled;
        return _powerButton;
    }
}
