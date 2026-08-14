using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>
/// Сессия на поддельном транспорте, без BLE (docs/LIB-DESIGN.md, «Сессия»). Проверяются места,
/// где такой код обычно ломается: чужой Cmd не будит, битая сумма роняется, таймаут
/// срабатывает, рваный поток собирается, две переписки подряд не путают ответы.
/// </summary>
public class HwscSessionTests
{
    /// <summary>Таймер, который срабатывает сразу вне зависимости от запрошенного dueTime —
    /// имитирует "время уже вышло" без реального ожидания нескольких секунд в тесте.</summary>
    private sealed class InstantTimeProvider : TimeProvider
    {
        // NB: голое "System." здесь не работает — TimeProvider.System (унаследованное
        // статическое свойство) заслоняет пространство имён System при поиске без квалификатора.
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            => new Timer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Таймер, который срабатывает ровно тогда, когда тест сам его об этом попросит — нужен там,
    /// где важен не сам факт таймаута, а раскладка событий ВОКРУГ него (замок на сдвиг 13.08.2026:
    /// таймаут → «осушение» → опоздавший ответ на СТАРЫЙ запрос приходит именно в это окно, не
    /// раньше и не позже). <see cref="InstantTimeProvider"/> для такой раскладки не годится — там
    /// оба таймера (ожидание ответа и осушение) срабатывают один за другим без зазора, в который
    /// тест успел бы что-то вставить.
    /// </summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _lock = new();
        private readonly Queue<(TimerCallback Callback, object? State)> _created = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_lock) _created.Enqueue((callback, state));
            return new ManualTimer();
        }

        /// <summary>Срабатывает следующий по очереди заведённый таймер. Ждёт (по-настоящему, но
        /// недолго и с запасом), если код теста обогнал async-продолжение и таймер ещё не успели
        /// завести — не гадание по времени, а страховка от невезучего планировщика.</summary>
        public async Task FireNextAsync()
        {
            var deadline = DateTime.UtcNow.AddSeconds(2);
            (TimerCallback Callback, object? State)? entry = null;
            while (entry is null && DateTime.UtcNow < deadline)
            {
                lock (_lock) { if (_created.Count > 0) entry = _created.Dequeue(); }
                if (entry is null) await Task.Delay(5);
            }
            if (entry is null) throw new InvalidOperationException("ManualTimeProvider: таймер не завели за 2 c");
            entry.Value.Callback(entry.Value.State);
        }

        private sealed class ManualTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class FakeLog : IHwscLog
    {
        public bool WantsRawFrames { get; set; }
        public readonly List<string> Actions = new();
        public readonly List<(HwscLogDirection Direction, string Hex)> RawCalls = new();

        public void Action(string message) => Actions.Add(message);
        public void Raw(HwscLogDirection direction, string hex) => RawCalls.Add((direction, hex));
    }

    // Живой прибор отвечает эхом кода запроса (docs/PROTOCOL.md §9 «Живой захват»), не удвоенным —
    // строгое ожидание в HwscSession теперь ждёт именно это (AltCmd/AcceptAnyResponse сняты).
    private static byte[] ValuesResponseFrame() => FrameCodec.Build(Cmd.GetValues, new byte[HwscValues.WireLength]);
    private static byte[] ConfigResponseFrame() => FrameCodec.Build(Cmd.GetConfig, new byte[HwscConfig.WireLength]);

    /// <summary>Транспорт, который просто запоминает отправленные кадры и никогда сам не отвечает.</summary>
    private static (HwscSession Session, List<byte[]> Sent) SilentSession(TimeProvider? time = null, IHwscLog? log = null)
    {
        var sent = new List<byte[]>();
        Task Send(byte[] frame, CancellationToken ct) { sent.Add(frame); return Task.CompletedTask; }
        return (new HwscSession(Send, time, log), sent);
    }

    // ------------------------------------------------------------ базовый обмен

    [Fact]
    public async Task RequestAsync_MatchingResponse_CompletesWithDecodedMessage()
    {
        var (session, _) = SilentSession();
        var task = session.RequestAsync(HwscRequests.Values(), CancellationToken.None);

        session.Receive(ValuesResponseFrame());

        var msg = await task;
        Assert.IsType<ValuesMessage>(msg);
    }

    // ------------------------------------------------------------ чужой Cmd не будит

    [Fact]
    public async Task Receive_ForeignCmd_DoesNotCompletePendingRequest()
    {
        var (session, _) = SilentSession();
        using var cts = new CancellationTokenSource();
        var task = session.RequestAsync(HwscRequests.Values(), cts.Token);

        session.Receive(ConfigResponseFrame());   // ждём 0x0C, пришло 0x0A

        Assert.False(task.IsCompleted);

        cts.Cancel();   // не оставляем настоящий 2-секундный таймер висеть после теста
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task Receive_ForeignCmd_ThenMatchingCmd_OnlyMatchingWakesIt()
    {
        var (session, _) = SilentSession();
        var task = session.RequestAsync(HwscRequests.Values(), CancellationToken.None);

        session.Receive(ConfigResponseFrame());
        Assert.False(task.IsCompleted);

        session.Receive(ValuesResponseFrame());
        var msg = await task;
        Assert.IsType<ValuesMessage>(msg);
    }

    // ------------------------------------------------------------ битая сумма

    [Fact]
    public void Receive_BadChecksum_IsCountedAndDropped()
    {
        var (session, _) = SilentSession();
        var bad = ValuesResponseFrame();
        bad[^1] ^= 0xFF;   // портим CHK

        session.Receive(bad);

        Assert.Equal(1, session.BadChecksumCount);
    }

    [Fact]
    public async Task Receive_BadChecksum_DoesNotWakePendingRequest_EvenWithMatchingCmd()
    {
        var (session, _) = SilentSession();
        using var cts = new CancellationTokenSource();
        var task = session.RequestAsync(HwscRequests.Values(), cts.Token);

        var bad = ValuesResponseFrame();
        bad[^1] ^= 0xFF;
        session.Receive(bad);

        Assert.False(task.IsCompleted);
        Assert.Equal(1, session.BadChecksumCount);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    // ------------------------------------------------------------ таймаут

    [Fact]
    public async Task RequestAsync_NoResponse_ThrowsTimeoutException()
    {
        var (session, _) = SilentSession(time: new InstantTimeProvider());

        var ex = await Assert.ThrowsAsync<TimeoutException>(
            () => session.RequestAsync(HwscRequests.Values(), CancellationToken.None));

        Assert.Contains("get_values", ex.Message);
    }

    [Fact]
    public async Task RequestAsync_Timeout_LogsAction()
    {
        var log = new FakeLog();
        var (session, _) = SilentSession(time: new InstantTimeProvider(), log: log);

        await Assert.ThrowsAsync<TimeoutException>(
            () => session.RequestAsync(HwscRequests.Values(), CancellationToken.None));

        Assert.Contains(log.Actions, a => a.Contains("таймаут", StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------ сдвиг: опоздавший ответ на
    // ------------------------------------------------------------ старый запрос не путается с новым

    /// <summary>Ждёт (по-настоящему, но недолго) появления сообщения в логе — точка синхронизации
    /// с async-продолжением внутри <c>RequestAsync</c>, а не гадание по времени.</summary>
    private static async Task WaitForLogAsync(FakeLog log, string substring)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (log.Actions.Exists(a => a.Contains(substring, StringComparison.OrdinalIgnoreCase))) return;
            await Task.Delay(5);
        }
        throw new InvalidOperationException($"лог не дождался '{substring}' за 2 c");
    }

    [Fact]
    public async Task RequestAsync_StaleResponseAfterTimeout_DoesNotAnswerNextSameCmdRequest()
    {
        // Замок на живой лог 13.08.2026 (владелец): опрос спрашивает get_config снова и снова
        // ОДНИМ И ТЕМ ЖЕ Cmd. Ответ на СТАРЫЙ запрос, опоздавший и пришедший уже во время ожидания
        // СЛЕДУЮЩЕГО такого же запроса, раньше отдавали за ответ на новый — свежий на вид, но
        // чужой по факту сдвиг, который сам себя поддерживал, пока не рвалась связь. Тест
        // воспроизводит именно эту раскладку по времени, с ручным таймером вместо реального
        // ожидания: таймаут первого запроса → «осушение» → опоздавший ответ приходит ровно в это
        // окно → второй (настоящий) запрос того же Cmd получает СВОЙ ответ, не чужой хвост.
        var time = new ManualTimeProvider();
        var log = new FakeLog();
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct) { sent.Add(frame); return Task.CompletedTask; }
        session = new HwscSession(Send, time, log);

        var firstTask = session.RequestAsync(HwscRequests.Config(), CancellationToken.None);
        await time.FireNextAsync();               // таймер ожидания ответа — уходим в ветку таймаута
        await WaitForLogAsync(log, "таймаут");     // ветка таймаута отработала: _pending уже пуст

        // "Хвост" — опоздавший ответ на ПЕРВЫЙ запрос — приходит прямо сейчас, пока RequestAsync
        // осушает канал вторым таймером. Ждать нечему (Receive синхронен): кадр обязан лечь
        // "незапрошенным", не "ответом".
        session.Receive(ConfigResponseFrame());
        Assert.Contains(log.Actions, a => a.Contains("незапрошенный", StringComparison.OrdinalIgnoreCase));

        // Осушение завершается — первый запрос честно падает таймаутом, не "хвостом".
        await time.FireNextAsync();
        await Assert.ThrowsAsync<TimeoutException>(() => firstTask);

        // Второй запрос — ТОТ ЖЕ Cmd, настоящий свежий ответ.
        var secondTask = session.RequestAsync(HwscRequests.Config(), CancellationToken.None);
        session.Receive(ConfigResponseFrame());
        var msg = await secondTask;

        Assert.IsType<ConfigMessage>(msg);   // получил СВОЙ ответ — сдвиг не унаследовался
        Assert.Equal(2, sent.Count);         // ровно два запроса ушло, не подмена одного другим
    }

    // ------------------------------------------------------------ рваный поток

    [Fact]
    public async Task Receive_FragmentedByteByByte_StillAssemblesAndCompletes()
    {
        var (session, _) = SilentSession();
        var task = session.RequestAsync(HwscRequests.Values(), CancellationToken.None);

        foreach (var b in ValuesResponseFrame())
            session.Receive(new[] { b });   // по одному байту, разными вызовами Receive

        var msg = await task;
        Assert.IsType<ValuesMessage>(msg);
    }

    // ------------------------------------------------------------ одна переписка за раз

    [Fact]
    public async Task RequestAsync_TwoInFlight_SecondWaitsAndAnswersDoNotCross()
    {
        var (session, sent) = SilentSession();

        var task1 = session.RequestAsync(HwscRequests.Values(), CancellationToken.None);
        Assert.Single(sent);   // второй запрос ещё не начат — кадр только от первого

        var task2 = session.RequestAsync(HwscRequests.Config(), CancellationToken.None);
        Assert.Single(sent);   // мост держит один запрос: второй кадр пока не ушёл

        session.Receive(ValuesResponseFrame());
        var msg1 = await task1;

        // освобождение очереди после task1 идёт асинхронным продолжением — дать ему шанс
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (sent.Count < 2 && DateTime.UtcNow < deadline) await Task.Delay(5);
        Assert.Equal(2, sent.Count);

        session.Receive(ConfigResponseFrame());
        var msg2 = await task2;

        Assert.IsType<ValuesMessage>(msg1);
        Assert.IsType<ConfigMessage>(msg2);
    }

    // ------------------------------------------------------------ лог: сырые байты по требованию

    [Fact]
    public async Task Receive_RawWantedFalse_HexNeverBuilt()
    {
        var log = new FakeLog { WantsRawFrames = false };
        var (session, _) = SilentSession(log: log);

        var task = session.RequestAsync(HwscRequests.Values(), CancellationToken.None);
        session.Receive(ValuesResponseFrame());
        await task;

        Assert.Empty(log.RawCalls);          // hex не строился и не передавался вовсе
        Assert.NotEmpty(log.Actions);         // а действия — идут всегда
    }

    [Fact]
    public async Task Receive_RawWantedTrue_HexPassedForBothDirections()
    {
        var log = new FakeLog { WantsRawFrames = true };
        var (session, _) = SilentSession(log: log);

        var task = session.RequestAsync(HwscRequests.Values(), CancellationToken.None);
        session.Receive(ValuesResponseFrame());
        await task;

        Assert.Contains(log.RawCalls, c => c.Direction == HwscLogDirection.Tx);
        Assert.Contains(log.RawCalls, c => c.Direction == HwscLogDirection.Rx);
    }

    [Fact]
    public void Receive_BadChecksum_LogsAction()
    {
        var log = new FakeLog();
        var (session, _) = SilentSession(log: log);
        var bad = ValuesResponseFrame();
        bad[^1] ^= 0xFF;

        session.Receive(bad);

        Assert.Contains(log.Actions, a => a.Contains("битой суммой", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Receive_ForeignCmd_LogsAction()
    {
        var log = new FakeLog();
        var (session, _) = SilentSession(log: log);
        using var cts = new CancellationTokenSource();
        var task = session.RequestAsync(HwscRequests.Values(), cts.Token);

        session.Receive(ConfigResponseFrame());

        Assert.Contains(log.Actions, a => a.Contains("0x05", StringComparison.OrdinalIgnoreCase));

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    // ------------------------------------------------------------ WriteAsync: не тот вид ловится

    [Fact]
    public async Task WriteAsync_StrField_RefusesBeforeTouchingTransport()
    {
        // Грех, который лечим: раньше Write слал Payload.F32 для любого поля, включая
        // строковые (0x1E — имя BLE). Теперь такая попытка должна упасть, а не уйти на провод.
        var field = new ConfigField(Id: 0x1E, Name: "ble_name", Unit: "", ConfigOffset: 52, Kind: ConfigFieldKind.Str);
        var sent = new List<byte[]>();
        Task Send(byte[] frame, CancellationToken ct) { sent.Add(frame); return Task.CompletedTask; }
        var session = new HwscSession(Send);

        await Assert.ThrowsAsync<NotSupportedException>(
            () => session.WriteAsync(field, 1.0f, CancellationToken.None));

        Assert.Empty(sent);   // ни ReadConfig "до", ни save_config не ушли — отказ на входе
    }

    // ------------------------------------------------------------ WriteAsync: один обмен, статус ответа

    [Fact]
    public async Task WriteAsync_LiveCapture_OutputVoltage134To125_IsAcked()
    {
        // Живой захват 13.08.2026: save_config(0x07, 125.0) кадром `06 07 00 00 fa 42 43` →
        // ответ `03 07 01 08` (эхо id, тело один байт 0x01). Замок на этот конкретный обмен.
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            sent.Add(frame);
            session!.Receive(new byte[] { 0x03, 0x07, Cmd.OkStatus, 0x08 });
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        var result = await session.WriteAsync(ConfigFields.OutputVoltage, 125.0f, CancellationToken.None);

        Assert.True(result.Acked);
        Assert.Equal(new byte[] { 0x06, 0x07, 0x00, 0x00, 0xFA, 0x42, 0x43 }, sent[0]);
    }

    [Fact]
    public async Task WriteAsync_RejectedByDevice_AckedFalse()
    {
        var field = ConfigFields.OutputCurrent;
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            session!.Receive(FrameCodec.Build(field.Id, new byte[] { 0x00 }));   // 0x00 — отказ
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        var result = await session.WriteAsync(field, 5.0f, CancellationToken.None);

        Assert.False(result.Acked);
    }

    [Fact]
    public async Task WriteAsync_DoesNotReReadConfig_OnlyOneFrameSent()
    {
        // Грех, который лечим: раньше WriteAsync читал CONFIG "до" и "после" — три обмена на
        // одну запись. Теперь ровно один кадр уходит на провод.
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            sent.Add(frame);
            session!.Receive(FrameCodec.Build(frame[1], new byte[] { Cmd.OkStatus }));
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        await session.WriteAsync(ConfigFields.OutputVoltage, 125.0f, CancellationToken.None);

        Assert.Single(sent);
        Assert.DoesNotContain(sent, f => f[1] == Cmd.GetConfig);   // ни "до", ни "после" не читалось
    }

    // ------------------------------------------------------------ SetOutputAsync: 0x0C, не поле CONFIG

    [Fact]
    public async Task SetOutputAsync_On_SendsU8Zero_ClosedMeansOn_AndReturnsAcked()
    {
        // ⚠ Полярность обратная интуиции (живой захват, владелец сверил с родным приложением):
        // 0 = замкнут = включён. Замок именно на это число — перепутать значит разомкнуть
        // выход кнопкой "включить" (уже случилось один раз, 13.08.2026).
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            sent.Add(frame);
            session!.Receive(FrameCodec.Build(Cmd.OutputOnId, new byte[] { Cmd.OkStatus }));
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        var result = await session.SetOutputAsync(on: true, CancellationToken.None);

        Assert.True(result.Acked);
        Assert.Equal(Cmd.OutputOnId, sent[0][1]);
        Assert.Equal((byte)0, sent[0][2]);   // тело — u8, ровно один байт значения: 0 = замкнут
        Assert.Equal(4, sent[0].Length);     // LEN,CMD,BODY[1],CHK — не 4-байтный float
    }

    [Fact]
    public async Task SetOutputAsync_Off_SendsU8One_OpenMeansOff()
    {
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            sent.Add(frame);
            session!.Receive(FrameCodec.Build(Cmd.OutputOnId, new byte[] { Cmd.OkStatus }));
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        await session.SetOutputAsync(on: false, CancellationToken.None);

        Assert.Equal((byte)1, sent[0][2]);   // 1 = разомкнут = выключен
    }

    [Fact]
    public async Task SetOutputAsync_DoesNotConsultValues_OnlyOneFrameSent()
    {
        // Грех, который лечим: план "проверить по VALUES" был отменён владельцем — тот же
        // один обмен, что и у обычной уставки.
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            sent.Add(frame);
            session!.Receive(FrameCodec.Build(Cmd.OutputOnId, new byte[] { Cmd.OkStatus }));
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        await session.SetOutputAsync(on: true, CancellationToken.None);

        Assert.Single(sent);
        Assert.DoesNotContain(sent, f => f[1] == Cmd.GetValues);
    }

    // ------------------------------------------------------------ коллизия 0x0C: телеметрия vs ack записи

    [Fact]
    public async Task ReadValuesAsync_46ByteBody_ViaLiveEchoCmd_ParsesAsValues()
    {
        // Живой прибор отвечает на get_values эхом 0x06 (docs/PROTOCOL.md §9), а этот же код в
        // старой таблице удвоенных ответов — RespChangePass; HwscDecoder её тоже держит и
        // разберёт кадр как PassResultMessage. ReadValuesAsync не должен на этом спотыкаться —
        // длина тела (46 байт) надёжнее кода.
        var (session, _) = SilentSession();
        var task = session.ReadValuesAsync(CancellationToken.None);

        session.Receive(FrameCodec.Build(Cmd.GetValues, new byte[HwscValues.WireLength]));

        var values = await task;
        Assert.NotNull(values);
    }

    [Fact]
    public async Task SetOutputAsync_OneByteBody_NotConfusedWithValues()
    {
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            sent.Add(frame);
            session!.Receive(FrameCodec.Build(Cmd.OutputOnId, new byte[] { Cmd.OkStatus }));   // 1 байт, не 46
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        var result = await session.SetOutputAsync(on: true, CancellationToken.None);

        Assert.True(result.Acked);   // разобралось как SaveAck, не как VALUES/UnknownMessage
    }

    [Fact]
    public async Task Reset_DropsHalfFrameFromPreviousLink()
    {
        // Замок на находку 13.08.2026: сессия живёт всё приложение и переживает обрывы.
        // Кадр, оборванный на середине, без сброса приклеится к первому кадру нового
        // подключения и тихо испортит разбор — без ошибки, без падения.
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            session!.Receive(FrameCodec.Build(Cmd.GetValues, new byte[HwscValues.WireLength]));
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);

        var whole = FrameCodec.Build(Cmd.GetValues, new byte[HwscValues.WireLength]);
        session.Receive(whole[..5]);   // связь оборвалась посреди кадра

        session.Reset();               // новое подключение

        var values = await session.ReadValuesAsync(CancellationToken.None);
        Assert.NotNull(values);        // без Reset хвост склеился бы с новым кадром
    }

    [Fact]
    public async Task Reset_FailsWaiterInsteadOfLeavingItHanging()
    {
        // Ждём, пока запрос реально уйдёт: ожидающий заводится перед отправкой, и сбрасывать
        // раньше этого мига бессмысленно — сбрасывать было бы нечего.
        var sent = new TaskCompletionSource();
        var session = new HwscSession((_, _) => { sent.TrySetResult(); return Task.CompletedTask; });

        var pending = session.ReadValuesAsync(CancellationToken.None);
        await sent.Task;

        session.Reset();

        // Ожидающий падает с ошибкой сразу, а не висит до таймаута.
        await Assert.ThrowsAnyAsync<Exception>(() => pending);
    }

    // ------------------------------------------------------------ выход из приложения ≠ уничтожение сессии

    [Fact]
    public async Task Disposed_ThenUsedAgain_ThrowsObjectDisposed()
    {
        // Ровно то, что случилось у владельца 13.08.2026: WheelCharge.Droid/MainActivity.OnDestroy
        // звал AppSession.Dispose() (→ HwscSession.Dispose() → семафор уничтожен) на объекте,
        // который живёт в HwscApplication дольше экрана — «назад» из приложения не всегда убивает
        // процесс, и следующее подключение падало на уничтоженном семафоре. Этот тест не «чинит»
        // то поведение (Dispose и должен необратимо уничтожать — так и задумано) — он документирует
        // ПОЧЕМУ звать Dispose на разделяемой, живущей дольше экрана сессии нельзя, и в паре со
        // следующим тестом закрепляет правильный путь: не молчаливо переживать Dispose, а заводить
        // НОВЫЙ экземпляр (HwscApplication.EnsureSession в Droid-проекте).
        var (session, _) = SilentSession();
        session.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => session.ReadValuesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task FreshSessionAfterDispose_NotTheSameInstance_WorksNormally()
    {
        // Замок на верный путь после «выхода и нового запуска»: старая (уничтоженная) сессия
        // остаётся мёртвой намеренно (см. тест выше), но приложение обязано завести ДРУГОЙ
        // экземпляр — не пытаться воскресить старый. Здесь это доказано на уровне библиотеки:
        // новый HwscSession, ничем не связанный с уничтоженным, ведёт себя как обычно —
        // подключение (в приложении) после явного выхода обязано проходить точно так же.
        var (oldSession, _) = SilentSession();
        oldSession.Dispose();

        var (freshSession, sent) = SilentSession();
        var task = freshSession.ReadValuesAsync(CancellationToken.None);
        freshSession.Receive(FrameCodec.Build(Cmd.GetValues, new byte[HwscValues.WireLength]));

        var values = await task;
        Assert.NotNull(values);
        Assert.Single(sent);
    }
}
