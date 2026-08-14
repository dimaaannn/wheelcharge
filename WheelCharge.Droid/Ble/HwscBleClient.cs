using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Android.Bluetooth;
using Android.Bluetooth.LE;
using Android.Content;
using Android.OS;
using WheelCharge.Protocol;
using Application = Android.App.Application;

namespace WheelCharge.Droid.Ble;

/// <summary>Одна найденная сканом BLE-точка. <see cref="AdvertisesHwscService"/> — рекламирует ли
/// объявление службу <c>ffe1</c> (docs/PROTOCOL.md §1, поправлено 13.08.2026 — раньше здесь по догадке
/// стояла несуществующая <c>ffe0</c>); только подсказка для списка, окончательно транспорт
/// совместимость проверяет при подключении — перебором ВСЕХ служб по флагам характеристик,
/// не по этой метке и не по одной жёстко заданной службе.</summary>
public sealed record DiscoveredHwscDevice(string Name, string Address, int Rssi, bool AdvertisesHwscService);

/// <summary>
/// BLE-транспорт зарядника GULI поверх Android BLE — приёмы взяты у
/// <c>WheelTalk.Droid/Ble/AndroidBleClient.cs</c> (скан каналом, ConnectGatt, discovery-задержка,
/// CCCD, MTU), но не код целиком: там очередь записи с повтором «занято» на десятки команд в
/// секунду от колеса — здесь одна переписка за раз держится самим <c>HwscSession</c>
/// (семафор `_turn`), и вторая очередь тут была бы лишней сущностью.
/// <para>
/// Знает только транспорт: кадр — чужая забота (<c>HwscSession</c>/<c>FrameAssembler</c>).
/// Разбора протокола здесь нет ни строки — сырые байты просто передаются наверх через
/// <see cref="FrameReceived"/>.
/// </para>
/// <para>
/// Характеристика на запись/приём выбирается **по флагам свойств, перебором ВСЕХ найденных
/// служб** (умеет <c>Write</c>/<c>WriteWithoutResponse</c> → пишем туда, умеет <c>Notify</c> →
/// подписываемся) — не по одной жёстко заданной службе и не по имени <c>ffe1</c>. Урок
/// 13.08.2026: в §1 «служба <c>ffe0</c>, характеристики <c>ffe1</c>/<c>ffe2</c>/<c>ffe3</c>
/// внутри неё» было ДОГАДКОЙ по обычаю HM-10, а не фактом из кода родного приложения. Факт (из
/// <c>temp/disasm/hwcdq/Utils/ble.dart</c> + статики <c>main.dart:504–521</c>): служба —
/// <c>ffe1</c>, notify — <c>ffe2</c>, запись — <c>ffe3</c>; службы <c>ffe0</c> не существует
/// вовсе. Прежний код искал характеристики строго внутри несуществующей <c>ffe0</c>, находил
/// пусто и сам обрывал только что поднятую связь — тишина в логе была этим кадром, не таймаутом.
/// Раз ошиблись в одной догадке — переберём все службы и полагаться будем только на флаги: если
/// у другого экземпляра моста роли <c>ffe2</c>/<c>ffe3</c> поменяются местами или UUID будут
/// вовсе другими, этот код всё равно найдёт нужную пару.
/// </para>
/// <para>
/// Notify приходит в binder-потоке Android, не в UI-потоке — <see cref="FrameReceived"/> и
/// сообщения в лог зовутся оттуда же; экран (в <c>MainActivity</c>) обязан перейти в UI-поток
/// сам, прежде чем трогать View.
/// </para>
/// </summary>
public sealed class HwscBleClient : IDisposable
{
    /// <summary>Только подсказка для списка найденного сканом (docs/PROTOCOL.md §1: служба <c>ffe1</c>,
    /// не <c>ffe0</c>) — реальный выбор характеристик при подключении её не спрашивает, смотрит
    /// на флаги во ВСЕХ службах подряд (см. <see cref="SelectCharacteristics"/>).</summary>
    private static readonly Java.Util.UUID HintServiceUuid = Java.Util.UUID.FromString("0000ffe1-0000-1000-8000-00805f9b34fb")!;
    private static readonly Java.Util.UUID CccdUuid = Java.Util.UUID.FromString("00002902-0000-1000-8000-00805f9b34fb")!;

    // Доказаны разбором родного приложения (docs/PROTOCOL.md §1): приём ffe2, запись ffe3. Это
    // предпочтение, а не условие: не нашлись — ищем по флагам, см. SelectCharacteristics.
    private static readonly Java.Util.UUID NotifyCharacteristicUuid = Java.Util.UUID.FromString("0000ffe2-0000-1000-8000-00805f9b34fb")!;
    private static readonly Java.Util.UUID WriteCharacteristicUuid = Java.Util.UUID.FromString("0000ffe3-0000-1000-8000-00805f9b34fb")!;

    private static readonly TimeSpan DiscoveryDelay = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan MtuTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(5);
    private const int WantedAttMtu = 247;

    private readonly IHwscLog _log;
    private readonly BluetoothAdapter _adapter;
    private readonly object _writeLock = new(); // на один обмен разом хватает — HwscSession и так сериализует переписку

    private BluetoothGatt? _gatt;
    private BluetoothGattCharacteristic? _notifyCharacteristic;
    private BluetoothGattCharacteristic? _writeCharacteristic;
    private volatile GattCallbackAdapter? _activeCallback;
    private TaskCompletionSource<bool>? _pendingWrite;
    private bool _disconnecting;

    /// <summary>Что нашлось при последнем discovery — не голое «не нашлось», а список того, что
    /// РЕАЛЬНО есть на этом экземпляре: карта служб уже прошла в лог сама (OnServicesDiscovered),
    /// это — короткая версия для сообщения человеку в <see cref="ConnectAsync"/> (владелец:
    /// «скажи словами, что нашлось вместо неё», а не голое «не удалось»).</summary>
    private volatile string _lastDiscoverySummary = "(discovery ещё не выполнялся)";

    /// <summary>Сырые байты из notify — без буферизации, прямиком в <c>HwscSession.Receive</c> (вызывающий сам решает, куда).</summary>
    public event Action<byte[]>? FrameReceived;

    /// <summary>Обрыв связи, не запрошенный нами (<see cref="DisconnectAsync"/>).</summary>
    public event Action? ConnectionLost;

    public HwscBleClient(IHwscLog log)
    {
        _log = log;
        var manager = (BluetoothManager?)Application.Context.GetSystemService(Context.BluetoothService);
        _adapter = manager?.Adapter ?? throw new InvalidOperationException("На этом телефоне нет адаптера Bluetooth.");
    }

    public async IAsyncEnumerable<DiscoveredHwscDevice> ScanAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var scanner = _adapter.BluetoothLeScanner
            ?? throw new InvalidOperationException("Bluetooth выключен — сканер недоступен.");

        var found = Channel.CreateUnbounded<DiscoveredHwscDevice>(new UnboundedChannelOptions { SingleReader = true });
        var callback = new ScanCallbackAdapter(found.Writer, HintServiceUuid);
        var settings = new ScanSettings.Builder()!.SetScanMode(Android.Bluetooth.LE.ScanMode.LowLatency)!.Build();

        _log.Action("скан: старт");
        scanner.StartScan(filters: null, settings: settings, callback: callback);
        try
        {
            await foreach (var device in found.Reader.ReadAllAsync(ct))
            {
                yield return device;
            }
        }
        finally
        {
            scanner.StopScan(callback);
            _log.Action("скан: стоп");
        }
    }

    /// <summary>
    /// Подключение, discovery, выбор характеристик по флагам, подписка на notify. Бросает при неудаче/таймауте.
    /// </summary>
    /// <remarks>
    /// Живой захват 13.08.2026 (владелец): второй вызов поверх ещё не закрытого <c>_gatt</c> —
    /// например, повторный тап, пока первая попытка ещё не дошла до пароля (BLE уже подключён,
    /// а <c>AppSession.IsConnected</c> ещё false — окно, в которое ничего не мешало войти второй
    /// раз) — раньше просто перезаписывал поля этого класса новым <c>ConnectGatt()</c>, не закрыв
    /// старый: Android-стек на некоторых прошивках в ответ тихо рвёт СТАРУЮ связь, а колбэк старой
    /// попытки к этому моменту уже «чужой» (<c>IsStale()</c>) и событие разрыва теряется без следа
    /// — ни «связь оборвана», ни что-либо ещё, только необъяснимое молчание после «подключено».
    /// Явное закрытие здесь — уже вторая линия обороны (первая — <see cref="AppSession.IsConnecting"/>
    /// у каждого места, что зовёт подключение), но эта не должна зависеть от того, что все
    /// вызывающие свою проверку не забыли.
    /// </remarks>
    public async Task ConnectAsync(string address, CancellationToken ct)
    {
        if (_gatt is not null)
        {
            _log.Action("подключение: закрываю незакрытую прошлую связь перед новой попыткой");
            CloseGatt();
        }

        var device = _adapter.GetRemoteDevice(address.ToUpperInvariant())
            ?? throw new InvalidOperationException($"«{address}» — не адрес Bluetooth.");

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callback = new GattCallbackAdapter(this, ready);
        _activeCallback = callback;

        _log.Action($"подключение к {address}…");
        _gatt = device.ConnectGatt(Application.Context, autoConnect: false, callback, BluetoothTransports.Le)
            ?? throw new InvalidOperationException($"Не удалось открыть GATT-соединение с {address}.");

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ConnectTimeout);
            using (timeout.Token.Register(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    ready.TrySetException(new System.OperationCanceledException(ct));
                    return;
                }

                // Тишина после Connected — та самая слепая зона: раньше терялась и на экране, и в
                // логе. Теперь попадает в общую ленту действий, а не только в исключение, которое
                // MainActivity ещё умеет потерять при повторном подключении.
                _log.Action($"таймаут {ConnectTimeout.TotalSeconds:F0} с: не дождались служб/подписки (последнее discovery: {_lastDiscoverySummary})");
                ready.TrySetException(new TimeoutException($"Прибор не отдал сервисы/подписку за {ConnectTimeout.TotalSeconds:F0} с."));
            }))
            {
                await ready.Task;
            }
        }
        catch
        {
            CloseGatt();
            throw;
        }

        if (_writeCharacteristic is null || _notifyCharacteristic is null)
        {
            CloseGatt();
            throw new InvalidOperationException(
                $"У прибора нет подходящей пары характеристик (запись+notify) ни в одной службе. {_lastDiscoverySummary}");
        }

        _log.Action("подключено, notify включён");
    }

    /// <summary>
    /// Разорвать связь по нашей воле. <paramref name="reason"/> — не для красоты: полдня искали
    /// разрыв вслепую именно потому, что лог называл факт («отключено»), не причину — при трёх
    /// одинаковых попытках подряд невозможно было отличить обычный уход человека от кода,
    /// разрывающего связь сам не сказав зачем (владелец 13.08.2026). Каждый вызывающий обязан
    /// назвать себя коротко: «повторное подключение поверх текущего», «пароль отвергнут», «кнопка
    /// Отключиться» и т.п.
    /// </summary>
    public Task DisconnectAsync(string reason)
    {
        _disconnecting = true;
        try { CloseGatt(); _log.Action($"отключено ({reason})"); }
        finally { _disconnecting = false; }
        return Task.CompletedTask;
    }

    private void CloseGatt()
    {
        var gatt = _gatt;
        _gatt = null;
        _notifyCharacteristic = null;
        _writeCharacteristic = null;
        _activeCallback = null;
        _pendingWrite?.TrySetCanceled();
        _pendingWrite = null;

        if (gatt is null) return;
        gatt.Disconnect();
        gatt.Close(); // без Close() слот соединения утекает, следующее подключение падает статусом 133
    }

    private void OnLinkLost()
    {
        if (_disconnecting) return;
        _log.Action("связь оборвана");
        CloseGatt();
        ConnectionLost?.Invoke();
    }

    /// <summary>
    /// Сигнатура нарочно совпадает с <c>Func&lt;byte[], CancellationToken, Task&gt;</c> —
    /// передаётся в <c>HwscSession</c> как <c>send</c> напрямую, без переходника.
    /// </summary>
    public async Task WriteAsync(byte[] frame, CancellationToken ct)
    {
        var gatt = _gatt;
        var characteristic = _writeCharacteristic;
        if (gatt is null || characteristic is null) throw new InvalidOperationException("Нет связи с прибором.");

        TaskCompletionSource<bool> pending;
        lock (_writeLock)
        {
            pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingWrite = pending;
        }

        bool accepted;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            accepted = gatt.WriteCharacteristic(characteristic, frame, (int)GattWriteType.NoResponse) == 0; // BluetoothStatusCodes.Success
        }
        else
        {
#pragma warning disable CA1422 // до 33 — единственный доступный путь
            characteristic.WriteType = GattWriteType.NoResponse;
            characteristic.SetValue(frame);
            accepted = gatt.WriteCharacteristic(characteristic);
#pragma warning restore CA1422
        }

        if (!accepted)
        {
            lock (_writeLock) { if (_pendingWrite == pending) _pendingWrite = null; }
            throw new InvalidOperationException("Стек BLE отказал в записи (занят или связь потеряна).");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(WriteTimeout);
        await using (timeoutCts.Token.UnsafeRegister(_ => pending.TrySetCanceled(), null))
        {
            try
            {
                await pending.Task;
            }
            catch (System.OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"Запись не подтверждена стеком за {WriteTimeout.TotalSeconds:F0} с.");
            }
        }
    }

    private void OnFrame(byte[] bytes) => FrameReceived?.Invoke(bytes);

    public void Dispose() => CloseGatt();

    private readonly record struct CharacteristicPair(BluetoothGattCharacteristic Notify, BluetoothGattCharacteristic Write);

    /// <summary>
    /// Выбор — по флагам свойств характеристики, перебором ВСЕХ служб прибора, не одной жёстко
    /// заданной (docs/PROTOCOL.md §1; урок 13.08.2026 — см. doc-комментарий класса). У этого моста
    /// notify/запись обычно сидят в одной службе (<c>ffe1</c>: <c>ffe2</c>+<c>ffe3</c>), но здесь
    /// это не предположение — если экземпляр разложит их по разным службам, характеристики всё
    /// равно найдутся, потому что ищем по всему дереву, а не внутри одной ожидаемой ветки.
    /// </summary>
    private static CharacteristicPair? SelectCharacteristics(BluetoothGatt gatt)
    {
        BluetoothGattCharacteristic? write = null, notify = null;          // по известным UUID
        BluetoothGattCharacteristic? anyWrite = null, anyNotify = null;    // запасной путь, по флагам

        foreach (var service in gatt.Services ?? [])
        {
            foreach (var c in service.Characteristics ?? [])
            {
                var props = c.Properties;
                bool canWrite = (props & (GattProperty.Write | GattProperty.WriteNoResponse)) != 0;
                bool canNotify = (props & GattProperty.Notify) != 0;
                string uuid = c.Uuid?.ToString() ?? "";

                // Сперва то, что доказано разбором родного приложения (docs/PROTOCOL.md §1):
                // запись — ffe3, приём — ffe2. Флаги при этом всё равно обязаны совпасть.
                if (write is null && canWrite && Same(uuid, WriteCharacteristicUuid)) write = c;
                if (notify is null && canNotify && Same(uuid, NotifyCharacteristicUuid)) notify = c;

                // Запасной путь — первая подходящая по флагам. Нужен, если у экземпляра моста
                // раскладка иная; но идёт вторым, иначе можно уцепиться за постороннюю службу
                // прибора (у неё тоже бывают Write/Notify) и «подключиться» в никуда.
                if (anyWrite is null && canWrite) anyWrite = c;
                if (anyNotify is null && canNotify) anyNotify = c;
            }
        }

        write ??= anyWrite;
        notify ??= anyNotify;
        return write is not null && notify is not null ? new CharacteristicPair(notify, write) : null;
    }

    private static bool Same(string uuid, Java.Util.UUID known) =>
        string.Equals(uuid, known.ToString(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Флаги характеристики человеческим текстом для карты служб — своя раскладка бит,
    /// а не голое <c>ToString()</c> целого числа: биндинг не всегда размечен как [Flags],
    /// и тогда `ToString()` отдал бы непонятное число вместо имён.</summary>
    private static string DescribeProperties(GattProperty props)
    {
        var names = new List<string>();
        if ((props & GattProperty.Broadcast) != 0) names.Add("Broadcast");
        if ((props & GattProperty.Read) != 0) names.Add("Read");
        if ((props & GattProperty.WriteNoResponse) != 0) names.Add("WriteNoResponse");
        if ((props & GattProperty.Write) != 0) names.Add("Write");
        if ((props & GattProperty.Notify) != 0) names.Add("Notify");
        if ((props & GattProperty.Indicate) != 0) names.Add("Indicate");
        if ((props & GattProperty.SignedWrite) != 0) names.Add("SignedWrite");
        if ((props & GattProperty.ExtendedProps) != 0) names.Add("ExtendedProps");
        return names.Count == 0 ? $"none(0x{(int)props:x2})" : string.Join(",", names);
    }

    private sealed class ScanCallbackAdapter(ChannelWriter<DiscoveredHwscDevice> writer, Java.Util.UUID serviceUuid) : ScanCallback
    {
        // Сравнение строкой, не оператором `==`: связанные Java-объекты в .NET for Android
        // сравниваются `==` по ссылке, а не по значению (Equals() — по значению, но строка короче и
        // не оставляет сомнений на месте чтения).
        private readonly string _serviceUuidText = serviceUuid.ToString()!;
        private readonly HashSet<string> _reported = [];

        public override void OnScanResult(ScanCallbackType callbackType, ScanResult? result)
        {
            string? address = result?.Device?.Address;
            if (address is null || !_reported.Add(address)) return;

            bool advertisesService = result!.ScanRecord?.ServiceUuids?
                .Any(u => string.Equals(u.Uuid?.ToString(), _serviceUuidText, StringComparison.OrdinalIgnoreCase)) ?? false;
            writer.TryWrite(new DiscoveredHwscDevice(result.Device?.Name ?? "", address, result.Rssi, advertisesService));
        }

        public override void OnScanFailed(ScanFailure errorCode) =>
            writer.TryComplete(new InvalidOperationException($"Скан BLE не удался: {errorCode}"));
    }

    private sealed class GattCallbackAdapter(HwscBleClient client, TaskCompletionSource ready) : BluetoothGattCallback
    {
        private bool _mtuAsked;

        private bool IsStale() => !ReferenceEquals(this, client._activeCallback);

        public override void OnConnectionStateChange(BluetoothGatt? gatt, GattStatus status, ProfileState newState)
        {
            if (IsStale()) return;
            client._log.Action($"состояние связи: {newState} ({(int)status})");

            if (newState == ProfileState.Connected)
            {
                // Discovery, запрошенный сразу по коннекту, часть мостов отдаёт молчанием — та же
                // задержка, что в AndroidBleClient.
                _ = Task.Delay(DiscoveryDelay).ContinueWith(_ => new Handler(Looper.MainLooper!).Post(() =>
                {
                    if (IsStale()) return;
                    client._log.Action("discovery: начат");
                    // DiscoverServices() возвращает false, если стек отказал ЗАПУСТИТЬ его — тогда
                    // OnServicesDiscovered не придёт вовсе, и без этой строки тишина неотличима от
                    // «прибор просто долго думает» (ровно та слепая зона, что уронила подключение
                    // 13.08.2026: Connected пришёл, а дальше — ничего).
                    bool started = gatt?.DiscoverServices() ?? false;
                    if (!started) client._log.Action("discovery: DiscoverServices() отказал сразу — стек занят или связь уже потеряна");
                }));
                return;
            }

            if (newState == ProfileState.Disconnected)
            {
                if (!ready.TrySetException(new InvalidOperationException($"Разрыв до готовности (статус {status})")))
                {
                    client.OnLinkLost();
                }
            }
        }

        public override void OnServicesDiscovered(BluetoothGatt? gatt, GattStatus status)
        {
            if (IsStale()) return;

            var services = gatt?.Services ?? [];
            client._log.Action($"discovery: исход {status}, служб найдено {services.Count}");

            // Главная добыча (владелец: «мы не знаем, что тут вообще есть») — полная карта, всегда
            // в ленту действий, не под переключателем сырых байт: это не байты протокола, а состав
            // прибора. Урок 13.08.2026: §1 называла службой то, чего не существует (см.
            // doc-комментарий класса) — теперь выбор ищет по ВСЕМ службам, а карта здесь и есть
            // доказательство того, что реально нашлось на данном экземпляре.
            foreach (var svc in services)
            {
                var chars = svc.Characteristics ?? [];
                client._log.Action($"  служба {svc.Uuid}: характеристик {chars.Count}");
                foreach (var c in chars)
                {
                    client._log.Action($"    характеристика {c.Uuid}  флаги=[{DescribeProperties(c.Properties)}]");
                }
            }

            var pair = gatt is null ? null : SelectCharacteristics(gatt);
            if (pair is not { Notify: var notify, Write: var write })
            {
                client._lastDiscoverySummary = services.Count == 0
                    ? "служб не оказалось совсем"
                    : "среди всех служб не нашлось характеристики с флагами Write/WriteNoResponse и отдельно Notify " +
                      $"— на приборе службы: {string.Join(", ", services.Select(s => s.Uuid?.ToString() ?? "?"))} (характеристики и флаги — в карте выше)";
                client._log.Action("выбор характеристик: " + client._lastDiscoverySummary);

                // Не ошибка транспорта — у прибора просто нет подходящей характеристики. Решение
                // (что сказать человеку) — дело ConnectAsync, здесь только отпускаем ожидание.
                ready.TrySetResult();
                return;
            }

            client._lastDiscoverySummary = $"выбраны write={write.Uuid}, notify={notify.Uuid}";
            client._log.Action(
                $"выбор характеристик: write={write.Uuid} [{DescribeProperties(write.Properties)}], " +
                $"notify={notify.Uuid} [{DescribeProperties(notify.Properties)}]");

            client._notifyCharacteristic = notify;
            client._writeCharacteristic = write;
            gatt!.SetCharacteristicNotification(notify, enable: true);

            var cccd = notify.GetDescriptor(CccdUuid);
            if (cccd is null)
            {
                client._log.Action("CCCD: у характеристики notify нет дескриптора 0x2902");
                ready.TrySetException(new InvalidOperationException("У характеристики notify нет дескриптора CCCD."));
                return;
            }

            client._log.Action($"CCCD: пишу дескриптор {cccd.Uuid} на {notify.Uuid}");
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                gatt.WriteDescriptor(cccd, BluetoothGattDescriptor.EnableNotificationValue!.ToArray());
            }
            else
            {
#pragma warning disable CA1422
                cccd.SetValue(BluetoothGattDescriptor.EnableNotificationValue!.ToArray());
                gatt.WriteDescriptor(cccd);
#pragma warning restore CA1422
            }
        }

        public override void OnDescriptorWrite(BluetoothGatt? gatt, BluetoothGattDescriptor? descriptor, GattStatus status)
        {
            if (IsStale()) return;
            client._log.Action($"CCCD: результат записи — {status}");

            if (status != GattStatus.Success)
            {
                ready.TrySetException(new InvalidOperationException($"Включение notify не удалось (статус {status})"));
                return;
            }

            // Необязательный шаг: не ответили — работаем на MTU по умолчанию, кадры и так
            // соберутся через несколько notify (FrameAssembler в библиотеке на это и рассчитан).
            if (gatt?.RequestMtu(WantedAttMtu) != true)
            {
                ready.TrySetResult();
                return;
            }

            _mtuAsked = true;
            _ = Task.Delay(MtuTimeout).ContinueWith(_ => ready.TrySetResult(), TaskScheduler.Default);
        }

        public override void OnMtuChanged(BluetoothGatt? gatt, int mtu, GattStatus status)
        {
            if (IsStale()) return;
            client._log.Action($"MTU={mtu} ({status})");
            if (_mtuAsked) ready.TrySetResult();
        }

        public override void OnCharacteristicWrite(BluetoothGatt? gatt, BluetoothGattCharacteristic? characteristic, GattStatus status)
        {
            if (IsStale()) return;
            var pending = client._pendingWrite;
            client._pendingWrite = null;
            pending?.TrySetResult(status == GattStatus.Success);
        }

        // Android 13 развела этот колбэк на два: byte[]-перегрузку (33+) и старую, читающую буфер
        // самой характеристики. Телефон стенда (BV6600Pro) — до 13, так что живы оба пути.
        public override void OnCharacteristicChanged(BluetoothGatt gatt, BluetoothGattCharacteristic characteristic, byte[] value)
        {
            if (IsStale()) return;
            client.OnFrame(value);
        }

#pragma warning disable CA1422, CS0672
        public override void OnCharacteristicChanged(BluetoothGatt? gatt, BluetoothGattCharacteristic? characteristic)
        {
            if (IsStale()) return;
            byte[]? value = characteristic?.GetValue();
            if (value is not null) client.OnFrame(value);
        }
#pragma warning restore CA1422, CS0672
    }
}
