using Android.App;
using Android.Content;
using Android.OS;
using WheelCharge.App.Charging;
using WheelCharge.Ui.Droid.Screens;
using WheelCharge.Ui.Droid.Widgets;
using Android.Content.PM;

namespace WheelCharge.Droid;

/// <summary>
/// Корневой экран приложения. Сама приборная панель — <see cref="MainScreen"/> из
/// <c>WheelCharge.Ui.Droid</c>: вёрстка и связка с живыми числами вынесены туда 13.08.2026, чтобы
/// стенд (<c>WheelCharge.Lab.Droid</c>) показывал <b>тот же код экрана</b>, а не копию. Здесь
/// осталось то, чего у стенда нет и быть не может: жизненный цикл <c>Activity</c>, погоня за связью
/// по BLE, переходы на соседние экраны и явный выход.
/// </summary>
[Activity(Name = "com.wheelcharge.droid.MainActivity", Label = "WheelCharge", MainLauncher = true, ScreenOrientation = ScreenOrientation.Portrait)]
public sealed class MainActivity : Activity
{
    private AppSession _app = null!;
    private MainScreen _screen = null!;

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
        // Обрыв, случившийся, пока экран уже виден (а не только при появлении), тоже обязан гнать
        // погоню — план 1.1 §1.3, шаг 2: не «один раз при старте».
        _app.Live.ConnectionChanged += OnConnectionChanged;
        MaybeStartChase();
    }

    protected override void OnStop()
    {
        _app.Live.ConnectionChanged -= OnConnectionChanged;
        StopChase(); // «Чего в этом шаге нет»: погони при закрытом экране быть не должно.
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

    // ------------------------------------------------------------- правило (WheelCharge.App.Charging.ReconnectPolicy)

    private bool HasSavedDevice() =>
        !string.IsNullOrEmpty(PasswordStore.LoadAddress(this)) && !string.IsNullOrEmpty(PasswordStore.Load(this));

    // Событие может прийти не из UI-потока (см. ChargerSession) — сюда же ведёт цепочка до
    // ShowConnectHint, которая трогает View.
    private void OnConnectionChanged() => RunOnUiThread(MaybeStartChase);

    /// <summary>
    /// Погоня по состоянию, не «один раз при старте» (владелец 14.08.2026, план 1.1 §1.3, шаг 2):
    /// решает <see cref="ReconnectPolicy.ShouldChase"/>, а не память о том, пытались мы уже или
    /// нет. Уже гонимся — второй заход не начинаем, ждём исхода первого.
    /// </summary>
    private void MaybeStartChase()
    {
        if (_chaseCts is not null) return;
        if (!ReconnectPolicy.ShouldChase(HasSavedDevice(), PasswordStore.LoadStoppedByUser(this), _app.IsConnected)) return;
        StartChase();
    }

    /// <summary>
    /// «Подключиться заново» — жест человека: гонится всегда, даже когда до этого правило молчало
    /// (иначе кнопка была бы бессмысленна ровно в тот момент, когда до неё дошли руки), и сбрасывает
    /// счётчик неудач — новая попытка начинает погоню с чистого листа, а не донашивает чужую паузу.
    /// </summary>
    internal void ReconnectToLastDevice() => StartChase();

    // ------------------------------------------------------------- погоня (план 1.1 §1.3, шаги 4-5)

    private const int MaxChaseAttempts = 3;
    private static readonly TimeSpan ChaseFirstPause = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ChaseMaxPause = TimeSpan.FromSeconds(30);

    private CancellationTokenSource? _chaseCts;

    private void StartChase()
    {
        _chaseCts?.Cancel();
        var cts = new CancellationTokenSource();
        _chaseCts = cts;
        _ = ChaseAsync(cts);
    }

    private void StopChase()
    {
        _chaseCts?.Cancel();
        _chaseCts = null;
    }

    /// <summary>Гонку кончает только тот, кто её начал — свежий <see cref="StartChase"/> мог уже
    /// заменить <see cref="_chaseCts"/> к моменту, когда этот вызов доходит до финала.</summary>
    private void FinishChase(CancellationTokenSource cts)
    {
        if (_chaseCts == cts) _chaseCts = null;
    }

    /// <summary>
    /// Несколько прямых попыток подряд, не одна (владелец 14.08.2026: «иногда переподключение не
    /// происходит» было следствием того, что неудача единственной попытки ничего больше не
    /// делала). Каждая попытка — прямой коннект: WheelTalk отмечает, что обрыв на ходу чаще всего
    /// полуоткрытый линк, и прямой коннект чинит его быстрее ожидания; их пассивное ожидание BLE
    /// сюда не переносим — прибор стоит у розетки, а не едет под человеком, ждать эфира ему не от
    /// кого. Пауза между попытками удваивается до потолка, чтобы выключенный прибор не стоил
    /// телефону батареи.
    /// </summary>
    private async Task ChaseAsync(CancellationTokenSource cts)
    {
        var ct = cts.Token;
        string? address = PasswordStore.LoadAddress(this);
        string? password = PasswordStore.Load(this);
        if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(password))
        {
            FinishChase(cts);
            return;
        }

        var pause = ChaseFirstPause;
        for (int attempt = 1; attempt <= MaxChaseAttempts; attempt++)
        {
            if (ct.IsCancellationRequested) return;

            var outcome = await AttemptConnectAsync(address, password, ct);
            if (ct.IsCancellationRequested) return;

            // Успех, запрошенный вручную пароль или запертый прибором линк — все три развязки уже
            // сказали своё слово (экран/ConnectionActivity), гнаться дальше нечего.
            if (outcome is ConnectOutcome.Success or ConnectOutcome.PasswordRequired or ConnectOutcome.PasswordRejected)
            {
                FinishChase(cts);
                return;
            }

            if (attempt == MaxChaseAttempts) break;

            try { await Task.Delay(pause, ct); }
            catch (System.OperationCanceledException) { return; }
            pause = TimeSpan.FromSeconds(Math.Min(pause.TotalSeconds * 2, ChaseMaxPause.TotalSeconds));
        }

        // Погоня обязана останавливаться с названной причиной, а не молча (владелец 14.08.2026,
        // шаг 5) — молчаливая остановка и выглядела как «иногда не работает». Путь назад — та же
        // кнопка связи: ReconnectToLastDevice начинает погоню заново.
        FinishChase(cts);
        _screen.ShowConnectHint($"прибор не отвечает после {MaxChaseAttempts} попыток — проверьте питание и Bluetooth, затем «Подключиться заново»");
    }

    private async Task<ConnectOutcome> AttemptConnectAsync(string address, string password, CancellationToken ct)
    {
        _screen.ShowConnectHint($"подключение к {address}…");

        // 25 с — с запасом на связь (BLE-подключение до 12 с) плюс возможный check_pass, у
        // которого свой таймаут+«осушение» (до 2×HwscSession.DefaultTimeout).
        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        attemptCts.CancelAfter(TimeSpan.FromSeconds(25));
        var result = await _app.ConnectAndLoginAsync(address, password, attemptCts.Token);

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
                _screen.ShowConnectHint("не удалось подключиться: " + result.Message);
                break;
            case ConnectOutcome.AlreadyConnecting:
                _screen.ShowConnectHint("подключение уже идёт — ждём");
                break;
        }
        return result.Outcome;
    }

    /// <summary>Боевая сторона <see cref="IScreenHost"/>: соседние экраны — отдельные
    /// <c>Activity</c>, «Отключиться» — настоящий разрыв BLE плюс отметка «ушёл сам», из-за
    /// которой погоня за связью больше не потащит прибор обратно.</summary>
    private sealed class AppScreenHost(MainActivity activity, AppSession app) : IScreenHost
    {
        public void OpenChart() => Open(typeof(ChartActivity));
        public void OpenMoreSetpoints() => Open(typeof(MoreSetpointsActivity));
        public void OpenReadings() => Open(typeof(ReadingsActivity));
        public void OpenLog() => Open(typeof(LogActivity));
        public void OpenConnection() => Open(typeof(ConnectionActivity));

        public ReconnectAction ReconnectAction =>
            ReconnectPolicy.ForButton(activity.HasSavedDevice(), PasswordStore.LoadStoppedByUser(activity));

        /// <summary>Кнопка связи — одно решение на оба случая (владелец 14.08.2026, план 1.1
        /// §1.3, шаг 3): прибор известен и не уходили сами — гонимся к тому же прибору заново, без
        /// поиска; иначе — поиск.</summary>
        public void Reconnect()
        {
            if (ReconnectAction == ReconnectAction.Reconnect) activity.ReconnectToLastDevice();
            else Open(typeof(ConnectionActivity));
        }

        public void Disconnect()
        {
            PasswordStore.SaveStoppedByUser(activity);
            activity.StopChase();
            _ = app.DisconnectAsync("кнопка «Отключиться»");
        }

        private void Open(Type screen) => activity.StartActivity(new Intent(activity, screen));
    }
}
