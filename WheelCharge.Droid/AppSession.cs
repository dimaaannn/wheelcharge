using WheelCharge.Droid.Ble;
using WheelCharge.Protocol;
using WheelCharge.Ui.Droid;
using WheelCharge.Ui.Droid.Logging;

namespace WheelCharge.Droid;

/// <summary>Итог одной попытки «подключиться и войти» (<see cref="AppSession.ConnectAndLoginAsync"/>).</summary>
internal enum ConnectOutcome
{
    /// <summary>Подключены и (если пароль был дан) вошли — опрос уже идёт.</summary>
    Success,

    /// <summary>Связь установлена, но пароль пуст — прибор ждёт, опрос не начат: не наше дело
    /// решать за человека, нужен ли прибору пароль вовсе.</summary>
    PasswordRequired,

    /// <summary>Пароль отвергнут — прибор заперт до переподключения (docs/PROTOCOL.md §9), связь уже
    /// разорвана этим же вызовом. Второй попытки тем же паролем здесь не будет: не наше дело.</summary>
    PasswordRejected,

    /// <summary>Не удалось даже связаться (BLE недоступен, таймаут, устройство не в радиусе).</summary>
    ConnectFailed,

    /// <summary>Другая попытка подключиться/войти уже идёт — вторая начата не была вовсе, чтобы
    /// не залезть поверх первой (владелец 13.08.2026, живой лог: две попытки на одном линке рвали
    /// связь молча, ни на что не пожаловавшись — см. <see cref="AppSession.ConnectAndLoginAsync"/>).</summary>
    AlreadyConnecting,
}

internal sealed record ConnectAttemptResult(ConnectOutcome Outcome, string? Message);

/// <summary>
/// Одно подключение — не Activity-шная утварь: экран подключения его открывает, экраны прибора им
/// пользуются, оба могут смениться, а связь должна пережить эту смену. Но не пережить ЯВНЫЙ выход
/// из приложения: владелец 13.08.2026 — «выход значит выход», и жест «назад из корня» обязан рвать
/// связь, гасить опрос и уничтожать объект целиком.
/// </summary>
/// <remarks>
/// <para>
/// <b>Здесь остался только транспорт и вход.</b> Живые числа — опрос, последние CONFIG/VALUES,
/// кольцо точек графика, события и счётчик видимых экранов — переехали в
/// <see cref="ChargerSession"/> (<c>WheelCharge.Ui.Droid</c>) 13.08.2026, чтобы стенд гонял тот же
/// цикл, а не свою копию. Экраны берут числа из <see cref="Live"/> и не знают ни про BLE, ни про
/// пароль; сюда обращаются только те, кто про связь и обязан знать: корневой экран
/// (автоподключение, явный выход) и экран подключения.
/// </para>
/// <para>
/// Отсюда — <see cref="HwscApplication.Session"/> нулевой между явным выходом и следующим стартом
/// корневого экрана: <c>EnsureSession()</c> заводит новый экземпляр (не переживший уничтожение
/// старого, с его убитым семафором — ровно та беда, что уже случилась 13.08.2026),
/// <c>TeardownSessionOnExplicitExit()</c> — уничтожает при выходе. Уход в фон («Домой», звонок,
/// переключение приложений) сюда не попадает вовсе: он глушит только опрос, через
/// <see cref="ChargerSession.LeaveForeground"/>.
/// </para>
/// </remarks>
public sealed class AppSession : IDisposable
{
    public UiHwscLog Log { get; } = new();
    public HwscBleClient Ble { get; }
    public HwscSession Session { get; }

    /// <summary>Общий API (docs/API-SPLIT.md) — единственная дверь, которой должно пользоваться
    /// приложение экранов. <c>Charger.Service</c> существует, но не наша часть.</summary>
    public Charger Charger { get; }

    /// <summary>Живые числа для экранов. Прибор в неё приносит <see cref="ConnectAndLoginAsync"/>,
    /// забирает <see cref="DisconnectAsync"/> и обрыв связи.</summary>
    public ChargerSession Live { get; }

    public bool IsConnected => Live.IsConnected;

    /// <summary>Обмен «подключиться и войти» уже идёт — авто-подключение при старте и ручной тап
    /// на экране подключения проверяют это перед тем, как начинать: не наше дело гнать два обмена
    /// разом на один и тот же линк.</summary>
    public bool IsConnecting { get; private set; }

    /// <summary>Имя устройства, показанное при сканировании — второе звено отката для шапки
    /// главного экрана. Запоминается даже при неудачной попытке: оно всё равно верно называет
    /// прибор по этому адресу.</summary>
    private string? _scannedDeviceName;

    public AppSession()
    {
        Ble = new HwscBleClient(Log);
        Session = new HwscSession(Ble.WriteAsync, log: Log);
        Charger = new Charger(Session);
        Live = new ChargerSession(Log);

        Ble.FrameReceived += bytes => Session.Receive(bytes);
        Ble.ConnectionLost += () =>
        {
            // Обрыв связи — не решение человека уйти (PasswordStore.StoppedByUser этим не
            // трогаем, тот флаг ставит только явная кнопка «Отключиться»). Погоня за связью после
            // обрыва есть (план 1.1 §1.3, владелец 14.08.2026), но живёт не здесь: Live.Detach()
            // подаёт сигнал через ChargerSession.ConnectionChanged, MainActivity слушает его и
            // решает, гнаться ли, через WheelCharge.App.Charging.ReconnectPolicy.
            Live.Detach();
        };
    }

    /// <summary>
    /// Подключиться и (если дан пароль) войти — один вызов на весь порядок, а не два действия,
    /// которые вызывающий обязан не перепутать местами. Опрос начинается ровно один раз — только
    /// после того, как вход состоялся или пароль не требовался: прибор на чтение до логина не
    /// отвечает, и первый же запрос уходил бы в пустоту таймаутом (живой лог 13.08.2026).
    /// </summary>
    /// <remarks>
    /// Живой лог 13.08.2026 (владелец): три попытки подряд молча рвались через ~100 мс после
    /// «подключено», ни разу не дойдя до <c>check_pass</c>. Причина — окно между «BLE подключён» и
    /// «вошли» длится не мгновение, а ни один из вызывающих это окно раньше не проверял и мог
    /// начать вторую попытку поверх первой. <see cref="IsConnecting"/> — первая линия обороны, у
    /// самого входа: если обмен уже идёт, второй здесь и не начнётся вовсе.
    /// </remarks>
    internal async Task<ConnectAttemptResult> ConnectAndLoginAsync(string address, string password, CancellationToken ct, string? deviceName = null)
    {
        if (IsConnecting) return new ConnectAttemptResult(ConnectOutcome.AlreadyConnecting, null);

        if (!string.IsNullOrWhiteSpace(deviceName)) _scannedDeviceName = deviceName;

        IsConnecting = true;
        try
        {
            try
            {
                // Сессия живёт всё приложение и переживает обрывы — забываем хвост прошлого
                // сеанса, иначе кадр, оборванный на середине, приклеится к первому кадру нового
                // подключения.
                Session.Reset();
                await Ble.ConnectAsync(address, ct);
            }
            catch (Exception ex)
            {
                return new ConnectAttemptResult(ConnectOutcome.ConnectFailed, ex.Message);
            }

            if (password.Length > 0)
            {
                bool ok;
                try
                {
                    ok = await Charger.CheckPasswordAsync(password, ct);
                }
                catch (Exception ex)
                {
                    await Ble.DisconnectAsync("сбой при проверке пароля: " + ex.Message);
                    return new ConnectAttemptResult(ConnectOutcome.ConnectFailed, ex.Message);
                }

                if (!ok)
                {
                    // Отвергнутый пароль запирает прибор до переподключения (docs/PROTOCOL.md §9) —
                    // вторую попытку тем же паролем в этот же линк не шлём, рвём связь сами и
                    // отдаём решение вызывающему (владелец, 13.08.2026: «не долби чтением»).
                    await Ble.DisconnectAsync("пароль отвергнут прибором");
                    return new ConnectAttemptResult(ConnectOutcome.PasswordRejected, null);
                }
            }
            else
            {
                // Пароль не дан — связь есть, но входа не было. Не решаем за человека, нужен ли
                // прибору пароль: остаёмся подключены и ждём, опрос не начинаем.
                return new ConnectAttemptResult(ConnectOutcome.PasswordRequired, null);
            }

            Live.Attach(new BleChargerDevice(Charger), address, _scannedDeviceName);
            return new ConnectAttemptResult(ConnectOutcome.Success, null);
        }
        finally
        {
            IsConnecting = false;
        }
    }

    public async Task DisconnectAsync(string reason)
    {
        Live.Detach();
        await Ble.DisconnectAsync(reason);
    }

    public void Dispose()
    {
        Live.Dispose();
        Ble.Dispose();
        Session.Dispose();
    }
}
