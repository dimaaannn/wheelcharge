using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Переписка с прибором: послал → дождался своего ответа → отдал разобранным. Транспорт
    /// снаружи делегатом (конструктор); приём — методом <see cref="Receive"/> из колбэка
    /// хозяина. Знает порядок обмена, не знает BLE (docs/LIB-DESIGN.md, «Сессия»).
    /// </summary>
    /// <remarks>
    /// С чего начать: телеметрия — <see cref="ReadValuesAsync"/> (хозяин опрашивает сам, по
    /// своему расписанию — библиотека таймер не заводит); текущие уставки —
    /// <see cref="ReadConfigAsync"/>; вход по паролю — <see cref="CheckPasswordAsync"/> (прибор
    /// без пароля тоже бывает — не обязателен, но отвергнутый пароль запирает прибор до
    /// переподключения); запись уставки — <see cref="WriteAsync"/>; включить/выключить выход —
    /// <see cref="SetOutputAsync"/>.
    /// </remarks>
    public sealed class HwscSession : IDisposable
    {
        /// <summary>
        /// Таймаут ожидания ответа по умолчанию — молчащий прибор не должен вешать вызывающего
        /// навечно. Было 2 с; живой лог 13.08.2026 (владелец) поймал прибор, ответивший на
        /// get_values через 3 с — с прежним таймаутом это гарантированный, а не редкий срыв.
        /// Занятой прибор — обычное дело (опрос раз в секунду сам его и занимает), не авария.
        /// </summary>
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(4);

        /// <summary>Байт «пароль принят» в ответе прибора на check_pass (живой захват 13.08.2026).</summary>
        private const byte PasswordOkStatus = 0x01;

        private readonly Func<byte[], CancellationToken, Task> _send;
        private readonly TimeProvider _time;
        private readonly IHwscLog _log;
        private readonly FrameAssembler _assembler = new();
        private readonly object _lock = new();
        private readonly SemaphoreSlim _turn = new(1, 1); // одна переписка за раз — мост держит один запрос

        private TaskCompletionSource<HwscMessage>? _pending;
        private byte _pendingCmd;
        private long _badChecksumCount;

        /// <summary>Кадры с битой суммой, отброшенные с момента создания сессии.</summary>
        public long BadChecksumCount => Interlocked.Read(ref _badChecksumCount);

        public HwscSession(Func<byte[], CancellationToken, Task> send, TimeProvider? time = null, IHwscLog? log = null)
        {
            _send = send ?? throw new ArgumentNullException(nameof(send));
            _time = time ?? TimeProvider.System;
            _log = log ?? NullHwscLog.Instance;
        }

        /// <summary>
        /// Кормить байтами из notify — можно звать из любого потока (колбэк BLE). Собирает
        /// кадры и будит ожидающего, если пришедший кадр — с тем самым <c>Cmd</c>, которого он
        /// ждёт; кадр с чужим <c>Cmd</c> ожидающего не будит, кадр с битой суммой роняется.
        /// </summary>
        public void Receive(byte[] bytes)
        {
            if (bytes is null || bytes.Length == 0) return;

            // Дешёвая проверка перед дорогим форматированием: hex собирается только если
            // получателю лога он вообще нужен.
            if (_log.WantsRawFrames) _log.Raw(HwscLogDirection.Rx, Hex(bytes));

            IReadOnlyList<HwscFrame> frames;
            lock (_lock) frames = _assembler.Feed(bytes);   // сборщик не потокобезопасен сам по себе

            foreach (var f in frames)
            {
                if (f.BadChecksum)
                {
                    Interlocked.Increment(ref _badChecksumCount);
                    _log.Action($"кадр с битой суммой (cmd=0x{f.Cmd:x2}, {f.Payload.Length} байт) — отброшен");
                    continue;   // битый кадр наверх не подсовывается
                }

                TaskCompletionSource<HwscMessage>? toComplete = null;
                bool hadPending;
                byte expectedSnapshot;
                lock (_lock)
                {
                    hadPending = _pending is not null;
                    expectedSnapshot = _pendingCmd;
                    if (_pending is not null && f.Cmd == _pendingCmd)
                    {
                        toComplete = _pending;
                        _pending = null;
                    }
                }

                if (toComplete is not null)
                {
                    _log.Action($"ответ 0x{f.Cmd:x2}, {f.Payload.Length} байт");
                    toComplete.TrySetResult(HwscDecoder.Decode(f.Cmd, f.Payload));
                }
                else
                {
                    // Признак рассинхрона (если ждали другое) либо обычная незапрошенная
                    // телеметрия (если не ждали ничего) — оба случая не будят ожидающего.
                    // Тело показываем ВСЕГДА, не под переключателем сырых: неопознанный кадр —
                    // это и есть то, ради чего потом лезут в логи, а пароля в ответах прибора
                    // не бывает (он только в запросе, docs/PROTOCOL.md §9).
                    string body = f.Payload.Length == 0 ? "пусто" : Hex(f.Payload);
                    _log.Action(hadPending
                        ? $"кадр 0x{f.Cmd:x2} не тот, кого ждали (0x{expectedSnapshot:x2}) — проигнорирован; тело: {body}"
                        : $"незапрошенный кадр 0x{f.Cmd:x2}, {f.Payload.Length} байт; тело: {body}");
                }
            }
        }

        /// <summary>
        /// Один обмен: послать запрос, дождаться СВОЕГО ответа (строго эхо кода запроса —
        /// docs/PROTOCOL.md §9 «Живой захват») или таймаута. Низкоуровневая плумбинг-точка для
        /// именованных методов чтения/записи ниже; наружу не торчит.
        /// </summary>
        internal async Task<HwscMessage> RequestAsync(HwscRequest request, CancellationToken ct)
        {
            await _turn.WaitAsync(ct).ConfigureAwait(false);   // одна переписка за раз
            try
            {
                var tcs = new TaskCompletionSource<HwscMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (_lock) { _pending = tcs; _pendingCmd = request.ExpectedCmd; }

                try
                {
                    _log.Action($"шлю {request.Name}");
                    if (_log.WantsRawFrames) _log.Raw(HwscLogDirection.Tx, Hex(request.Frame));
                    await _send(request.Frame, ct).ConfigureAwait(false);
                }
                catch
                {
                    lock (_lock) { if (_pending == tcs) _pending = null; }
                    throw;
                }

                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                try
                {
                    var delayTask = Task.Delay(DefaultTimeout, _time, delayCts.Token);
                    var winner = await Task.WhenAny(tcs.Task, delayTask).ConfigureAwait(false);

                    lock (_lock) { if (_pending == tcs) _pending = null; }

                    if (winner == tcs.Task)
                        return await tcs.Task.ConfigureAwait(false);

                    ct.ThrowIfCancellationRequested();
                    _log.Action($"таймаут {DefaultTimeout.TotalSeconds:0.###} c: не дождались {request.Name} (0x{request.ExpectedCmd:x2})");

                    // «Грязная линия» (владелец 13.08.2026, живой лог): сдвиг сам себя
                    // поддерживает — опоздавший ответ на ЭТОТ вопрос может прийти уже во время
                    // СЛЕДУЮЩЕГО запроса, и если у того тот же Cmd (обычное дело у циклического
                    // опроса — get_config/get_values раз за разом), кадр примут за ответ на него.
                    // _pending уже null (см. выше) — кадр, придя прямо сейчас, ляжет
                    // «незапрошенным» и будет отброшен безопасно (Receive это уже умеет). Ждём ещё
                    // один такой же срок с пустым _pending, не пуская следующий запрос раньше:
                    // канал этим гарантированно освобождается от хвоста, прежде чем кому-то снова
                    // будет что терять от путаницы. Reset() — та же чистка, что при новом
                    // подключении: не только _pending (уже пуст), но и сборщик, если что-то
                    // собиралось частично.
                    //
                    // Полной гарантии протокол не даёт (эха без номера — два ответа одного Cmd не
                    // отличить друг от друга по одним только байтам), но именно НАБЛЮДЁННЫЙ каскад
                    // (ответ на 1–3 с позже таймаута, следом сразу новый запрос того же рода) это
                    // окно закрывает: к моменту, когда следующий запрос реально уйдёт, у хвоста
                    // было ещё столько же времени, сколько на него отвели изначально.
                    Reset();
                    try { await Task.Delay(DefaultTimeout, _time, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { /* внешняя отмена важнее ожидания хвоста */ }

                    throw new TimeoutException(
                        $"HwscSession: нет ответа {request.Name} (0x{request.ExpectedCmd:x2}) за {DefaultTimeout.TotalSeconds:0.###} c");
                }
                finally
                {
                    delayCts.Cancel();   // не оставляем висящий таймер, если победил ответ
                }
            }
            finally
            {
                _turn.Release();
            }
        }

        /// <summary>Прочитать версию прошивки прибора.</summary>
        public async Task<string> ReadFirmwareAsync(CancellationToken ct)
        {
            var msg = await RequestAsync(HwscRequests.FirmwareVersion(), ct).ConfigureAwait(false);
            return msg is FwVersionMessage fw ? fw.Version : throw Unexpected(msg);
        }

        /// <summary>Прочитать телеметрию (VALUES) — хозяин опрашивает сам, библиотека таймер не заводит.</summary>
        public async Task<HwscValues> ReadValuesAsync(CancellationToken ct)
        {
            var msg = await RequestAsync(HwscRequests.Values(), ct).ConfigureAwait(false);
            if (msg is ValuesMessage v) return v.Values;
            // Живой прибор эхо-кодом 0x06 (docs/PROTOCOL.md §9) совпадает по значению с RespChangePass
            // в старой таблице удвоенных кодов (HwscDecoder её тоже держит) — decoder разберёт
            // как PassResultMessage. Длина тела надёжнее кода: 46 байт бывают только у VALUES.
            if (msg.RawPayload.Length == HwscValues.WireLength) return HwscValues.Parse(msg.RawPayload);
            throw Unexpected(msg);
        }

        /// <summary>Прочитать текущие уставки/калибровки (CONFIG).</summary>
        public async Task<HwscConfig> ReadConfigAsync(CancellationToken ct)
        {
            var msg = await RequestAsync(HwscRequests.Config(), ct).ConfigureAwait(false);
            if (msg is ConfigMessage c) return c.Config;
            // Живой прибор отвечает эхо-кодом 0x05 (docs/PROTOCOL.md §9), которого нет в диспетче
            // HwscDecoder (там всё ещё удвоенный 0x0A) — кадр разбирается как UnknownMessage,
            // но длина тела однозначна: 103 либо 101 байт (`tps_2.0.1`) бывают только у CONFIG.
            if (msg.RawPayload.Length is HwscConfig.WireLength or HwscConfig.ShortWireLength)
                return HwscConfig.Parse(msg.RawPayload);
            throw Unexpected(msg);
        }

        /// <summary>
        /// Проверка пароля. Успех определяется «от противного»: неверный пароль — это код
        /// <see cref="Cmd.RespCheckPass"/> (0x04), всё остальное родное приложение считает
        /// годным и идёт читать дальше (main.dart:1465–1466, `cmp #4` / `b.ne`). Живой прибор
        /// 13.08.2026 на принятый пароль отвечает кадром 0x02 с телом `00`.
        /// </summary>
        public async Task<bool> CheckPasswordAsync(string password, CancellationToken ct)
        {
            var msg = await RequestAsync(HwscRequests.CheckPassword(password), ct).ConfigureAwait(false);
            // Живой прибор отвечает эхом 0x02 и одним байтом: 0x01 — принят, 0x00 — отвергнут
            // (проверено перебором семи упаковок пароля, 13.08.2026: все дали 0x00, верхний
            // регистр hex — 0x01). Старое «статус в payload[1] == 0x02» относится к другой
            // ревизии и оставлено вторым допустимым признаком.
            bool ok = (msg.RawPayload.Length >= 1 && msg.RawPayload[0] == PasswordOkStatus)
                      || (msg.RawPayload.Length >= 2 && msg.RawPayload[1] == Cmd.SaveOkStatus);
            bool wrong = !ok;
            _log.Action($"пароль: ответ 0x{msg.Cmd:x2}, тело {(msg.RawPayload.Length == 0 ? "пусто" : Hex(msg.RawPayload))} — {(wrong ? "отвергнут" : "принят")}");
            return !wrong;
        }

        /// <summary>
        /// Записать уставку: один обмен — послать save_config, дождаться ответа, статус
        /// <c>0x01</c> значит принято (живой захват 13.08.2026, docs/PROTOCOL.md §9). Перечитку
        /// заводить не нужно: прибор отвечает честным статусом, а три обмена на одну запись —
        /// лишний риск на связи, которая рвётся от простоя (владелец, отменяет прежнее
        /// требование docs/LIB-DESIGN.md «Запись с проверкой»).
        /// </summary>
        public async Task<WriteResult> WriteAsync(ConfigField field, float value, CancellationToken ct)
        {
            if (field is null) throw new ArgumentNullException(nameof(field));

            // Явный отказ ДО обращения к прибору: не тот вид (строка) или значение мимо
            // диапазона/дробное для u8/u16 — не тратим кадр на устройство впустую.
            field.SerializeValue(value);

            var ackMsg = await RequestAsync(HwscRequests.Write(field, value), ct).ConfigureAwait(false);
            bool acked = ackMsg is SaveAckMessage { Ok: true };

            string unit = field.Unit.Length == 0 ? "" : " " + field.Unit;
            _log.Action(
                $"запись {field.Name} (id=0x{field.Id:x2}) = {value.ToString(CultureInfo.InvariantCulture)}{unit}: " +
                $"{(acked ? "принято" : "не подтверждено")}");

            return new WriteResult(acked);
        }

        /// <summary>То же для строковых полей (имя BLE, язык экрана) — см.
        /// <see cref="ConfigField.SerializeValue(string)"/>: docs/PROTOCOL.md §3, UTF-8 байты как есть.</summary>
        public async Task<WriteResult> WriteAsync(ConfigField field, string value, CancellationToken ct)
        {
            if (field is null) throw new ArgumentNullException(nameof(field));

            field.SerializeValue(value);   // ранняя проверка вида — до похода на провод

            var ackMsg = await RequestAsync(HwscRequests.Write(field, value), ct).ConfigureAwait(false);
            bool acked = ackMsg is SaveAckMessage { Ok: true };

            _log.Action($"запись {field.Name} (id=0x{field.Id:x2}) = \"{value}\": {(acked ? "принято" : "не подтверждено")}");

            return new WriteResult(acked);
        }

        /// <summary>
        /// Включить/выключить выход — кнопка "Open output"/"Close output"
        /// (<c>save_config(Cmd.OutputOnId, 0/1)</c>). Не поле CONFIG: состояние живёт в
        /// телеметрии (<c>VALUES.OutputOn</c>), но подтверждение — тот же один обмен, что и у
        /// <see cref="WriteAsync"/> (владелец, 13.08.2026): статус ответа, без переспроса VALUES.
        /// </summary>
        public async Task<WriteResult> SetOutputAsync(bool on, CancellationToken ct)
        {
            var ackMsg = await RequestAsync(HwscRequests.SetOutput(on), ct).ConfigureAwait(false);
            bool acked = ackMsg is SaveAckMessage { Ok: true };

            _log.Action($"выход {(on ? "включить" : "выключить")}: {(acked ? "принято" : "не подтверждено")}");

            return new WriteResult(acked);
        }

        private static InvalidOperationException Unexpected(HwscMessage msg) =>
            new($"HwscSession: неожиданный ответ {msg.GetType().Name} (cmd=0x{msg.Cmd:x2})");

        private static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", " ").ToLowerInvariant();

        /// <summary>
        /// Забыть недособранные байты и ожидание ответа. **Звать при каждом новом подключении.**
        /// Сессия переживает обрыв связи (у потребителя она обычно одна на всё приложение), и
        /// кадр, оборванный на середине, иначе доживает в буфере до следующего сеанса и портит
        /// первые кадры после переподключения — тихо, без ошибки.
        /// </summary>
        public void Reset()
        {
            TaskCompletionSource<HwscMessage>? orphan;
            lock (_lock)
            {
                _assembler.Reset();
                orphan = _pending;
                _pending = null;
            }
            orphan?.TrySetException(new InvalidOperationException("HwscSession: связь оборвана, ответа не будет"));
        }

        public void Dispose() => _turn.Dispose();
    }

    /// <summary>Итог <see cref="HwscSession.WriteAsync"/>/<see cref="HwscSession.SetOutputAsync"/>:
    /// подтвердил ли прибор приём статусом ответа. Ни значения "до", ни "после" библиотека
    /// больше не читает — перечитка отменена владельцем 13.08.2026 (см. WriteAsync).</summary>
    public sealed record WriteResult(bool Acked);
}
