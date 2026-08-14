using System.Globalization;
using Android.App;
using Android.Text;
using Android.Views;
using Android.Widget;
using WheelCharge.Protocol;
using WheelCharge.Ui.Droid.Widgets;

namespace WheelCharge.Ui.Droid.Screens;

/// <summary>
/// «Ещё настройки уставок» (docs/APP-DESIGN.md §5) — прочие десять ручек общего API, которых нет на
/// главном экране. Список, не панель приборов: здесь ничего не меряется каждую секунду, только
/// задаётся — каждая строка читается из CONFIG один раз при открытии экрана (дальнейший опрос
/// нужен, чтобы показать что-то сразу и не потерять связь простоем; сами поля не перетираются
/// повторно — правка руками не должна исчезать под следующим тиком).
/// </summary>
public sealed class MoreSetpointsScreen
{
    // С запасом над худшим случаем самой сессии — см. тот же расчёт в MainScreen.
    private static readonly TimeSpan WriteTimeout = HwscSession.DefaultTimeout + HwscSession.DefaultTimeout + TimeSpan.FromSeconds(2);

    private readonly Activity _activity;
    private readonly ChargerSession _session;

    private bool _initialized;
    private bool _suppressToggleEvents;

    private readonly List<Action<HwscConfig>> _populators = [];
    private readonly List<View> _writeControls = [];

    private readonly TextView _connectionHeader;

    private (EditText Input, Button Button) _secondaryVoltage;
    private (EditText Input, Button Button) _secondaryCurrent;
    private bool _twoStageOn;

    public MoreSetpointsScreen(Activity activity, ChargerSession session)
    {
        _activity = activity;
        _session = session;

        var content = ViewFactory.VerticalLayout(activity);

        _connectionHeader = ViewFactory.Label(activity, "…", 16);
        content.AddView(_connectionHeader);
        content.AddView(ViewFactory.Divider(activity));

        content.AddView(ViewFactory.SectionHeader(activity, "Автостоп"));
        AddNumberField(content, "Ток отключения", ConfigFields.ShutdownCurrent, "А",
            (v, ct) => _session.SetShutdownCurrentAsync(v, ct));
        AddSwitchField(content, "Останавливаться по току отсечки", ConfigFields.AutoStop,
            (v, ct) => _session.SetAutoStopAsync(v, ct));

        content.AddView(ViewFactory.SectionHeader(activity, "Вторая ступень"));
        AddSwitchField(content, "Двухступенчатая зарядка", ConfigFields.TwoStageChargingEnabled,
            (v, ct) => _session.SetTwoStageChargingEnabledAsync(v, ct),
            onChanged: v => { _twoStageOn = v; UpdateSecondaryEnabled(_session.IsConnected); });
        _secondaryVoltage = AddNumberField(content, "Напряжение второй ступени", ConfigFields.SecondaryVoltage, "В",
            (v, ct) => _session.SetSecondaryVoltageAsync(v, ct), trackEnabled: false);
        _secondaryCurrent = AddNumberField(content, "Ток второй ступени", ConfigFields.SecondaryCurrent, "А",
            (v, ct) => _session.SetSecondaryCurrentAsync(v, ct), trackEnabled: false);
        UpdateSecondaryEnabled(false); // до первого Populate/RefreshConnectionState — видно, но недоступно

        content.AddView(ViewFactory.SectionHeader(activity, "При включении прибора"));
        // Владелец сверил живым захватом: бит здесь означает «НЕ подавать питание при включении»,
        // не «подавать» — подпись переключателя названа буквально по правде байта, без инверсии,
        // чтобы не повторить капкан, уже однажды пойманный на выходе питания.
        AddSwitchField(content, "Не подавать питание при включении", ConfigFields.PowerOffAtStartup,
            (v, ct) => _session.SetPowerOffAtStartupAsync(v, ct));

        content.AddView(ViewFactory.SectionHeader(activity, "Ограничение мощности"));
        AddNumberField(content, "Ограничение мощности", ConfigFields.LimitPower, "Вт",
            (v, ct) => _session.SetLimitPowerAsync(v, ct));

        content.AddView(ViewFactory.SectionHeader(activity, "Плавный пуск"));
        AddNumberField(content, "Коэффициент плавного пуска", ConfigFields.SoftStartCoefficient, "",
            (v, ct) => _session.SetSoftStartCoefficientAsync(v, ct));

        content.AddView(ViewFactory.SectionHeader(activity, "Управление с прибора"));
        AddSwitchField(content, "Кнопки на приборе", ConfigFields.ButtonControl,
            (v, ct) => _session.SetButtonControlAsync(v, ct));

        content.AddView(ViewFactory.SectionHeader(activity, "Имя устройства в эфире"));
        AddTextField(content, "Имя BLE", ConfigFields.BleName,
            (v, ct) => _session.SetBleNameAsync(v, ct));

        // Root — контейнер, а не сам ScrollView (план 1.1 §1.1, путь B3). EdgeToEdge ставит паддинг
        // на Root; если Root и есть ScrollView, паддинг достаётся видимой полосе, а не высоте
        // прокрутки, и клавиатура ложится поверх поля в фокусе (капкан разведки: «стенд покажет не
        // то, что бой» — на стенде вокруг экрана уже стоит свой контейнер, здесь его заводим и в
        // бою). Сжатие высоты контейнера — единственное, что доскроллит ScrollView к полю само,
        // руками прокруткой не занимаемся (см. docs/research-keyboard.md, «почему паддинг — половина пути»).
        var scroll = new ScrollView(activity) { LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent) };
        scroll.AddView(content);
        var root = new FrameLayout(activity);
        root.AddView(scroll);
        Root = root;

        if (_session.LastConfig is { } config) Populate(config);
    }

    public View Root { get; }

    public void Attach()
    {
        _session.ConnectionChanged += OnConnectionChanged;
        _session.ConfigUpdated += OnConfigUpdated;
        _session.EnterForeground(); // здесь тоже живые CONFIG — опрос нужен, пока экран виден
        RefreshConnectionState();
    }

    public void Detach()
    {
        _session.LeaveForeground();
        _session.ConnectionChanged -= OnConnectionChanged;
        _session.ConfigUpdated -= OnConfigUpdated;
    }

    private void OnConnectionChanged() => _activity.RunOnUiThread(RefreshConnectionState);
    private void OnConfigUpdated(HwscConfig config) => _activity.RunOnUiThread(() => Populate(config));

    private void Populate(HwscConfig config)
    {
        if (_initialized) return; // не перетираем то, что человек уже мог начать печатать
        foreach (var populate in _populators) populate(config);
        _initialized = true;
    }

    private void RefreshConnectionState()
    {
        bool connected = _session.IsConnected;
        _connectionHeader.Text = _session.ConnectionHeaderText;

        // §4: все элементы записи блокируются при обрыве — поля ввода и кнопки разом.
        foreach (var control in _writeControls) control.Enabled = connected;
        UpdateSecondaryEnabled(connected);
    }

    private void UpdateSecondaryEnabled(bool connected)
    {
        bool enabled = connected && _twoStageOn;
        _secondaryVoltage.Input.Enabled = enabled;
        _secondaryVoltage.Button.Enabled = enabled;
        _secondaryCurrent.Input.Enabled = enabled;
        _secondaryCurrent.Button.Enabled = enabled;
    }

    // ------------------------------------------------------------- строки списка

    private (EditText Input, Button Button) AddNumberField(LinearLayout container, string label, ConfigField field, string unit,
        Func<float, CancellationToken, Task<WriteResult>> write, bool trackEnabled = true)
    {
        var row = ViewFactory.HorizontalLayout(_activity);
        row.AddView(ViewFactory.Label(_activity, label));
        var input = new EditText(_activity)
        {
            InputType = InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned,
            Hint = unit,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f),
        };
        row.AddView(input);
        var button = ViewFactory.ActionButton(_activity, "Записать");
        row.AddView(button);
        container.AddView(row);

        var status = ViewFactory.Label(_activity, "");
        status.Visibility = ViewStates.Gone;
        container.AddView(status);

        button.Click += async (_, _) =>
        {
            if (!float.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            {
                WriteFeedback.ShowInputError(status);
                return;
            }

            WriteFeedback.ShowPending(status);
            var outcome = await WriteFeedback.ExecuteAsync(ct => write(value, ct), CancellationToken.None, WriteTimeout);
            WriteFeedback.Show(status, outcome);
            WriteFeedback.FlashButton(button, outcome);
        };

        _populators.Add(config => input.Text = (ConfigValue.TryRead(field, config) ?? 0f).ToString("0.00", CultureInfo.InvariantCulture));
        if (trackEnabled) { _writeControls.Add(input); _writeControls.Add(button); }
        return (input, button);
    }

    private void AddSwitchField(LinearLayout container, string label, ConfigField field,
        Func<bool, CancellationToken, Task<WriteResult>> write, Action<bool>? onChanged = null)
    {
        var row = ViewFactory.HorizontalLayout(_activity);
        row.AddView(ViewFactory.Label(_activity, label));
        var sw = new Switch(_activity);
        row.AddView(sw);
        container.AddView(row);

        var status = ViewFactory.Label(_activity, "");
        status.Visibility = ViewStates.Gone;
        container.AddView(status);

        sw.CheckedChange += async (_, _) =>
        {
            if (_suppressToggleEvents) return;
            onChanged?.Invoke(sw.Checked);
            WriteFeedback.ShowPending(status);
            var outcome = await WriteFeedback.ExecuteAsync(ct => write(sw.Checked, ct), CancellationToken.None, WriteTimeout);
            WriteFeedback.Show(status, outcome);
        };

        _populators.Add(config =>
        {
            _suppressToggleEvents = true;
            sw.Checked = ConfigValue.TryRead(field, config) is { } v && v != 0f;
            _suppressToggleEvents = false;
            onChanged?.Invoke(sw.Checked);
        });
        _writeControls.Add(sw);
    }

    private void AddTextField(LinearLayout container, string label, ConfigField field,
        Func<string, CancellationToken, Task<WriteResult>> write)
    {
        var row = ViewFactory.HorizontalLayout(_activity);
        row.AddView(ViewFactory.Label(_activity, label));
        var input = new EditText(_activity)
        {
            InputType = InputTypes.ClassText,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f),
        };
        row.AddView(input);
        var button = ViewFactory.ActionButton(_activity, "Записать");
        row.AddView(button);
        container.AddView(row);

        var status = ViewFactory.Label(_activity, "");
        status.Visibility = ViewStates.Gone;
        container.AddView(status);

        button.Click += async (_, _) =>
        {
            string text = input.Text ?? "";
            WriteFeedback.ShowPending(status);
            var outcome = await WriteFeedback.ExecuteAsync(ct => write(text, ct), CancellationToken.None, WriteTimeout);
            WriteFeedback.Show(status, outcome);
            WriteFeedback.FlashButton(button, outcome);
        };

        _populators.Add(config =>
            input.Text = field.Kind == ConfigFieldKind.Str ? ConfigValue.ReadString(field, config) : "");
        _writeControls.Add(input);
        _writeControls.Add(button);
    }
}
