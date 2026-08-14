using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using WheelCharge.Droid.Ble;
using WheelCharge.Ui.Droid.Widgets;

namespace WheelCharge.Droid;

/// <summary>
/// Страница подключения — приём с эталона <c>WheelTalk.Droid/Scan/ScanActivity.cs</c>: поиск
/// начинается сам при появлении экрана и останавливается при уходе с него, кнопки «Сканировать»
/// нет. Отличие от эталона по существу задачи: здесь одно устройство, а не список привязанных
/// колёс, и подключение сразу пробует войти сохранённым паролем — так делает и само родное
/// приложение зарядника (проверка входа сразу по коннекту, до чтения чего бы то ни было —
/// FRAME-DISASM-NOTES.md §«Вопрос 2» прошлого дознания).
/// <para>
/// Успешный вход закрывает этот экран (<c>Finish()</c>) — <see cref="MainActivity"/> всегда
/// жив в основании стека и сам подхватит открывшееся подключение через
/// <see cref="Ui.Droid.ChargerSession.ConnectionChanged"/>, когда снова станет видимым.
/// </para>
/// </summary>
[Activity(Label = "WheelCharge — подключение", ScreenOrientation = ScreenOrientation.Portrait,
    WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class ConnectionActivity : Activity
{
    private static readonly TimeSpan ScanWindow = TimeSpan.FromSeconds(15);

    private AppSession _app = null!;
    private LinearLayout _devicesLayout = null!;
    private TextView _statusLabel = null!;
    private EditText _passwordInput = null!;
    private Button _loginButton = null!;

    private CancellationTokenSource? _scanCts;
    private Task? _scanTask;
    private string? _selectedAddress;
    private string? _selectedName;
    private bool _busy;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // Открывается только с главного экрана — сессия уже обязана существовать (EnsureSession
        // звалась в MainActivity.OnCreate).
        _app = ((HwscApplication)Application!).Session
            ?? throw new InvalidOperationException("HwscApplication.Session не создана — экран открыт мимо MainActivity");
        var root = BuildUi();
        SetContentView(root);
        EdgeToEdge.Apply(this, root); // строго после SetContentView — см. Ui/EdgeToEdge.cs
        _passwordInput.Text = PasswordStore.Load(this) ?? "";
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        BleReadiness.OnRequestPermissionsResult(requestCode, grantResults);
    }

    protected override void OnStart()
    {
        base.OnStart();
        StartScan();
    }

    protected override void OnStop()
    {
        StopScan();
        base.OnStop();
    }

    // ------------------------------------------------------------- поиск

    private async void StartScan()
    {
        if (_scanCts is not null) return; // OnStart приходит и после возврата из диалога разрешений

        if (await BleReadiness.FindProblemAsync(this) is { } problem)
        {
            _statusLabel.Text = problem;
            return;
        }

        _devicesLayout.RemoveAllViews();
        _statusLabel.Text = "поиск…";
        _scanCts = new CancellationTokenSource();
        _scanTask = RunScanAsync(_scanCts.Token);
        await _scanTask;
    }

    private async Task RunScanAsync(CancellationToken ct)
    {
        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(ScanWindow);
        try
        {
            await foreach (var device in _app.Ble.ScanAsync(window.Token))
            {
                AddDeviceRow(device);
            }
        }
        catch (System.OperationCanceledException) { /* ушли с экрана или истекло окно поиска — не ошибка */ }
        catch (Exception ex)
        {
            _statusLabel.Text = "поиск не удался: " + ex.Message;
            return;
        }

        if (!ct.IsCancellationRequested)
            _statusLabel.Text = _devicesLayout.ChildCount == 0 ? "устройств не найдено" : "выберите устройство";
    }

    private void StopScan()
    {
        _scanCts?.Cancel();
        _scanCts = null;
        _scanTask = null;
    }

    private void AddDeviceRow(DiscoveredHwscDevice device)
    {
        string label = $"{(device.Name.Length == 0 ? "(без имени)" : device.Name)}   {device.Address}   rssi={device.Rssi}"
            + (device.AdvertisesHwscService ? "   [ffe1]" : "");

        var row = ViewFactory.ActionButton(this, label);
        row.Click += (_, _) => OnDeviceTapped(device.Address, device.Name);
        _devicesLayout.AddView(row);
    }

    // ------------------------------------------------------------- подключение + вход

    private void OnDeviceTapped(string address, string name)
    {
        _selectedAddress = address;
        _selectedName = name;
        _ = ConnectAndLoginAsync(address, name);
    }

    private void OnLoginClicked()
    {
        if (_selectedAddress is { } address) _ = ConnectAndLoginAsync(address, _selectedName);
        else _statusLabel.Text = "сначала выберите устройство из списка";
    }

    /// <summary>
    /// Подключение — всегда заново, даже если уже были подключены: неверный пароль запирает
    /// прибор до переподключения (владелец), и досылать check_pass в тот же линк бессмысленно —
    /// новый линк снимает блокировку, повторный запрос в старый — нет. Сам порядок «сначала
    /// связь, потом вход, потом опрос» и его границы — внутри <see cref="AppSession.ConnectAndLoginAsync"/>,
    /// здесь только слова для каждого исхода.
    /// </summary>
    private async Task ConnectAndLoginAsync(string address, string? name)
    {
        if (_busy) return;
        _busy = true;
        _loginButton.Enabled = false;
        try
        {
            StopScan();
            _statusLabel.Text = $"подключение к {address}…";

            if (_app.IsConnected) await _app.DisconnectAsync("повторное подключение с экрана подключения");

            string password = _passwordInput.Text ?? "";
            // 25 с — с запасом на связь (BLE-подключение до 12 с) плюс возможный check_pass, у
            // которого свой таймаут+«осушение» (до 2×HwscSession.DefaultTimeout).
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var result = await _app.ConnectAndLoginAsync(address, password, cts.Token, name);

            switch (result.Outcome)
            {
                case ConnectOutcome.PasswordRequired:
                    _statusLabel.Text = "подключено — введите пароль и нажмите «Войти»";
                    break;

                case ConnectOutcome.PasswordRejected:
                    // «Так и скажи и не долби чтением» — ни повторной попытки на этом линке, ни
                    // перехода дальше: прибор заперт до следующего входа (следующего тапа).
                    _statusLabel.Text = "пароль отвергнут — прибор заперт до переподключения, попробуйте ещё раз";
                    break;

                case ConnectOutcome.ConnectFailed:
                    _statusLabel.Text = "не удалось подключиться: " + result.Message;
                    break;

                case ConnectOutcome.AlreadyConnecting:
                    // Другая попытка (например, автоподключение при старте) уже идёт на этом же
                    // приборе — вторую здесь не начинаем (владелец 13.08.2026: раньше именно это
                    // молча рвало связь ещё до пароля). Не ошибка — подождать и попробовать снова.
                    _statusLabel.Text = "подключение уже идёт (возможно, автоматическое) — подождите и попробуйте снова";
                    break;

                case ConnectOutcome.Success:
                    // Тот же жест, что «выбор колеса» у WheelTalk (UserSettingsStore.SaveWheel) —
                    // запоминает прибор для автоподключения и снимает «отключено пользователем».
                    PasswordStore.SaveDevice(this, address);
                    PasswordStore.Save(this, password);
                    _statusLabel.Text = "вход выполнен";
                    // Не StartActivity: MainActivity уже ждёт снизу в стеке (это она открыла нас
                    // кнопкой «Подключиться») — Finish() просто откроет её, а не создаст поверх
                    // второй экземпляр.
                    Finish();
                    break;
            }
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "не удалось подключиться: " + ex.Message;
        }
        finally
        {
            _busy = false;
            _loginButton.Enabled = true;
        }
    }

    // ------------------------------------------------------------- построение экрана

    private View BuildUi()
    {
        var content = ViewFactory.VerticalLayout(this);

        content.AddView(ViewFactory.SectionHeader(this, "Пароль"));
        _passwordInput = new EditText(this) { InputType = InputTypes.ClassText | InputTypes.TextVariationPassword, Hint = "пароль" };
        content.AddView(_passwordInput);
        _loginButton = ViewFactory.ActionButton(this, "Войти");
        _loginButton.Click += (_, _) => OnLoginClicked();
        content.AddView(_loginButton);

        content.AddView(ViewFactory.Divider(this));
        content.AddView(ViewFactory.SectionHeader(this, "Устройства"));
        _statusLabel = ViewFactory.Label(this, "поиск…");
        content.AddView(_statusLabel);
        _devicesLayout = ViewFactory.VerticalLayout(this);
        content.AddView(_devicesLayout);

        var scroll = new ScrollView(this);
        scroll.AddView(content);

        // Корень экрана — контейнер вокруг прокрутки, а не сама прокрутка (план 1.1 §1.1, тот же
        // приём, что на «Ещё настройках»): паддинг от EdgeToEdge достаётся контейнеру и уменьшает
        // высоту прокрутки, и та сама доскроллит к полю пароля из-под клавиатуры. Паддинг на самой
        // прокрутке этого не даёт — её высота остаётся прежней.
        var root = new FrameLayout(this);
        root.AddView(scroll, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return root;
    }
}
