using Android.App;
using Android.Content;
using Android.OS;
using WheelCharge.Ui.Droid.Screens;
using WheelCharge.Ui.Droid.Widgets;
using Android.Content.PM;

namespace WheelCharge.Droid;

/// <summary>
/// Корневой экран приложения. Сама приборная панель — <see cref="MainScreen"/> из
/// <c>WheelCharge.Ui.Droid</c>: вёрстка и связка с живыми числами вынесены туда 13.08.2026, чтобы
/// стенд (<c>WheelCharge.Lab.Droid</c>) показывал <b>тот же код экрана</b>, а не копию. Здесь
/// осталось то, чего у стенда нет и быть не может: жизненный цикл <c>Activity</c>, автоподключение
/// по BLE, переходы на соседние экраны и явный выход.
/// </summary>
[Activity(Name = "com.wheelcharge.droid.MainActivity", Label = "WheelCharge", MainLauncher = true, ScreenOrientation = ScreenOrientation.Portrait)]
public sealed class MainActivity : Activity
{
    private AppSession _app = null!;
    private MainScreen _screen = null!;
    private bool _autoConnectTried;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // Корень стека — единственный, кто заводит сессию заново после явного выхода
        // (HwscApplication.EnsureSession): все прочие экраны открываются либо им самим, либо
        // навигацией из него, и к их OnCreate сессия уже обязана существовать.
        _app = ((HwscApplication)Application!).EnsureSession();
        _screen = new MainScreen(this, _app.Live, new AppScreenHost(this, _app));

        SetContentView(_screen.Root);
        EdgeToEdge.Apply(this, _screen.Root); // строго после SetContentView — см. Widgets/EdgeToEdge.cs
    }

    protected override void OnStart()
    {
        base.OnStart();
        _screen.Attach();
        TryAutoConnect();
    }

    protected override void OnStop()
    {
        _screen.Detach();
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        // «Назад из корня» — явный выход, не уход в фон (владелец 13.08.2026: «выход значит
        // выход»). Сессия рвёт связь, останавливает опрос и уничтожается насовсем здесь, синхронно
        // (OnDestroy — синхронный колбэк, процесс могут убить следом). Следующий запуск корневого
        // экрана заведёт СВЕЖУЮ сессию (EnsureSession в OnCreate), не труп этой.
        if (IsFinishing) ((HwscApplication)Application!).TeardownSessionOnExplicitExit();
        base.OnDestroy();
    }

    /// <summary>
    /// Повторное подключение к тому же прибору — кнопкой «Подключиться заново» после обрыва.
    /// Отличается от автоподключения при старте двумя вещами: работает и тогда, когда человек
    /// сам отключался (флаг «ушёл по своей воле» тут не при чём — он же и просит вернуться), и
    /// не молчит при неудаче.
    /// </summary>
    internal void ReconnectToLastDevice()
    {
        string? address = PasswordStore.LoadAddress(this);
        string? password = PasswordStore.Load(this);
        if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(password))
        {
            // Повторять нечего — прибор ещё не выбирали либо пароль стёрт. Тогда поиск.
            StartActivity(new Intent(this, typeof(ConnectionActivity)));
            return;
        }

        _autoConnectTried = true;   // ручная попытка заменяет автоматическую, гнаться вдвоём незачем
        _ = AutoConnectAsync(address, password);
    }

    // ------------------------------------------------------------- автоподключение при старте

    private void TryAutoConnect()
    {
        if (_autoConnectTried) return;
        _autoConnectTried = true;

        if (_app.IsConnected || _app.IsConnecting) return; // уже подключены/подключаемся — гнаться некуда

        string? address = PasswordStore.LoadAddress(this);
        string? password = PasswordStore.Load(this);
        if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(password)) return; // прибор ещё не выбирали

        if (PasswordStore.LoadStoppedByUser(this)) return; // сам отключился — не тащим обратно

        _ = AutoConnectAsync(address, password);
    }

    private async Task AutoConnectAsync(string address, string password)
    {
        _screen.ShowConnectHint($"подключение к {address}…");

        // 25 с — с запасом на связь (BLE-подключение до 12 с) плюс возможный check_pass, у
        // которого свой таймаут+«осушение» (до 2×HwscSession.DefaultTimeout).
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var result = await _app.ConnectAndLoginAsync(address, password, cts.Token);

        switch (result.Outcome)
        {
            case ConnectOutcome.Success:
                _screen.ShowConnectHint(null); // экран сам переключится по ConnectionChanged
                break;
            case ConnectOutcome.PasswordRejected:
                // Сохранённый пароль устарел — вторую попытку тем же паролем не делаем (см.
                // AppSession.ConnectAndLoginAsync), чистим его и открываем экран входа.
                PasswordStore.Save(this, "");
                _screen.ShowConnectHint("сохранённый пароль отвергнут — войдите заново");
                StartActivity(new Intent(this, typeof(ConnectionActivity)));
                break;
            case ConnectOutcome.PasswordRequired:
                _screen.ShowConnectHint("подключено, но пароль не сохранён — войдите заново");
                break;
            case ConnectOutcome.ConnectFailed:
                _screen.ShowConnectHint("не удалось подключиться автоматически: " + result.Message);
                break;
            case ConnectOutcome.AlreadyConnecting:
                _screen.ShowConnectHint("подключение уже идёт — попробуйте ещё раз позже");
                break;
        }
    }

    /// <summary>Боевая сторона <see cref="IScreenHost"/>: соседние экраны — отдельные
    /// <c>Activity</c>, «Отключиться» — настоящий разрыв BLE плюс отметка «ушёл сам», из-за
    /// которой автоподключение больше не потащит прибор обратно.</summary>
    private sealed class AppScreenHost(MainActivity activity, AppSession app) : IScreenHost
    {
        public void OpenChart() => Open(typeof(ChartActivity));
        public void OpenMoreSetpoints() => Open(typeof(MoreSetpointsActivity));
        public void OpenReadings() => Open(typeof(ReadingsActivity));
        public void OpenLog() => Open(typeof(LogActivity));
        public void OpenConnection() => Open(typeof(ConnectionActivity));

        /// <summary>«Подключиться заново» — тем же адресом и тем же паролем, без списка приборов
        /// (владелец 14.08.2026). Нет сохранённого адреса или пароля — идти всё же в поиск: без
        /// них повторять нечего.</summary>
        public void Reconnect() => activity.ReconnectToLastDevice();

        public void Disconnect()
        {
            PasswordStore.SaveStoppedByUser(activity);
            _ = app.DisconnectAsync("кнопка «Отключиться»");
        }

        private void Open(Type screen) => activity.StartActivity(new Intent(activity, screen));
    }
}
