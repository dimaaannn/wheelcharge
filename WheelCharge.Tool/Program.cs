using System.Threading.Channels;
using WheelCharge.Protocol;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace WheelCharge.Tool;

internal static class Program
{
    static readonly Guid ServiceFfe0 = new("0000ffe0-0000-1000-8000-00805f9b34fb");

    static async Task<int> Main(string[] args)
    {
        if (args.Length == 0) { Usage(); return 1; }
        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "test":        return SelfTest();
                case "scan":        await Scan(); return 0;
                case "read":        await Read(Arg(args, "--address")); return 0;
                case "monitor":     await Monitor(Arg(args, "--address")); return 0;
                case "set":         await Set(args); return 0;
                case "pass-change": await PassChange(args); return 0;
                case "pass-check":  await PassCheck(args); return 0;
                default: Usage(); return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Ошибка: " + ex.Message);
            return 2;
        }
    }

    static void Usage()
    {
        Console.WriteLine("""
        hwsc — стендовый BLE-клиент GULI "HW Smart Charger" (модуль hwcdq)

          hwsc test                                  offline-самотест кодека (без BLE)
          hwsc scan                                  поиск устройств (метит сервис ffe0)
          hwsc read    --address <AA:BB:..>          FW, SN, CONFIG, VALUES
          hwsc monitor --address <AA:BB:..>          опрос телеметрии VALUES раз в секунду
          hwsc set     --address <..> --id 0x12 --float 72.0
          hwsc set     --address <..> --id 0x07 --u8 1
          hwsc set     --address <..> --id 0x1a --u16 100
          hwsc set     --address <..> --id 0x30 --hex "00 01 02"
          hwsc pass-change --address <..> --old <пароль> --new <пароль>
          hwsc pass-check  --address <..> --pass <пароль>

        ВНИМАНИЕ: запись калибровок/уставок способна вывести модуль за рабочий диапазон.
        Сначала выполните read и сохраните исходный CONFIG.
        """);
    }

    static string Arg(string[] a, string key)
    {
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == key) return a[i + 1];
        throw new ArgumentException($"нужен параметр {key}");
    }
    static string? ArgOpt(string[] a, string key)
    {
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == key) return a[i + 1];
        return null;
    }

    // --------------------------------------------------------------- offline тест
    static int SelfTest()
    {
        int fail = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "  ok  " : " FAIL ") + what); if (!ok) fail++; }

        var f = FrameCodec.Build(Cmd.GetValues);
        Check(BitConverter.ToString(f) == "02-06-06", "build get_values = 02 06 06");

        try { FrameCodec.Build(0x10, new byte[FrameCodec.MaxPayloadLength + 1]); Check(false, "guard: payload>253 бросает ArgumentException"); }
        catch (ArgumentException) { Check(true, "guard: payload>253 бросает ArgumentException"); }

        // синтетический ответ VALUES (0x0C): 9×f32 + u8 + 2×f32 + u8 = 46 байт
        var pl = new List<byte>();
        foreach (var v in new float[] { 72.1f, 10.5f, 757f, 0, 0, 0, 0, 0, 0.98f })
            pl.AddRange(FrameCodec.WriteF32LE(v));
        pl.Add(1);
        pl.AddRange(FrameCodec.WriteF32LE(48.0f));
        pl.AddRange(FrameCodec.WriteF32LE(1.2f));
        pl.Add(0);
        var resp = FrameCodec.Build(Cmd.RespValues, pl.ToArray());

        var asm = new FrameAssembler();
        var got = asm.Feed(resp);
        Check(got.Count == 1 && !got[0].BadChecksum && got[0].Cmd == Cmd.RespValues && got[0].Payload.Length == 46,
            "FrameAssembler.Feed собирает VALUES кадр");
        var msg = HwscDecoder.Decode(got[0].Cmd, got[0].Payload);
        var vals = ((ValuesMessage)msg).Values;
        Check(Math.Abs(vals.InputVoltage - 72.1f) < 1e-3, "decode InputVoltage == 72.1");

        // битая сумма
        var badFrame = FrameCodec.Build(Cmd.RespValues, pl.ToArray());
        badFrame[^1] ^= 0xFF;
        var badGot = new FrameAssembler().Feed(badFrame);
        Check(badGot.Count == 1 && badGot[0].BadChecksum, "детект битой контрольной суммы");

        // фрагментация: скармливаем по байту
        var frAsm = new FrameAssembler();
        int frames = 0;
        foreach (var by in resp) frames += frAsm.Feed(new[] { by }).Count;
        Check(frames == 1, "сборка кадра из побайтового потока");

        Console.WriteLine(fail == 0 ? "\nВСЕ ТЕСТЫ ПРОШЛИ" : $"\nПРОВАЛЕНО: {fail}");
        return fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------- scan
    static async Task Scan()
    {
        Console.WriteLine("Скан BLE (8 c)…  (Ctrl+C для выхода)");
        var seen = new HashSet<ulong>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) =>
        {
            if (!seen.Add(e.BluetoothAddress)) return;
            bool hasFfe0 = e.Advertisement.ServiceUuids.Contains(ServiceFfe0);
            string name = string.IsNullOrEmpty(e.Advertisement.LocalName) ? "(no name)" : e.Advertisement.LocalName;
            Console.WriteLine($"  {FmtAddr(e.BluetoothAddress)}  rssi={e.RawSignalStrengthInDBm,4}  {name}{(hasFfe0 ? "   <-- ffe0!" : "")}");
        };
        watcher.Start();
        await Task.Delay(8000);
        watcher.Stop();
    }

    // ------------------------------------------------------------------- read
    // Сырой hex печатается ДО разбора: на стенде это главная добыча, и она не должна
    // пропасть, если тело пришло неожиданной длины и структура не разобралась.
    static async Task Read(string address)
    {
        await using var dev = await BleLink.ConnectAsync(ParseAddr(address), ServiceFfe0);

        Console.WriteLine("FW version:");
        var fw = await dev.RequestAsync(Cmd.FwVerReq, want: Cmd.FwVerResp);
        if (fw is null) Console.WriteLine("   нет ответа");
        else
        {
            Console.WriteLine("   raw: " + Hex(fw));
            if (HwscDecoder.Decode(Cmd.FwVerResp, fw) is FwVersionMessage fwMsg)
                Console.WriteLine("   = " + fwMsg.Version);
        }

        // Серийник намеренно НЕ запрашивается: его код 0x07 — тот же байт, которым пишется
        // уставка выходного напряжения (docs/PROTOCOL.md §3, коллизия от 13.08.2026). Для управления
        // серийник не нужен, а цена промаха — испорченная уставка у живого прибора.
        Console.WriteLine("Serial: пропущен намеренно (код 0x07 делится с записью напряжения)");

        Console.WriteLine("CONFIG:");
        var cfg = await dev.RequestAsync(Cmd.GetConfig, want: Cmd.RespConfig);
        if (cfg is null) Console.WriteLine("   нет ответа");
        else
        {
            Console.WriteLine("   raw: " + Hex(cfg));
            if (HwscDecoder.Decode(Cmd.RespConfig, cfg) is ConfigMessage cfgMsg)
                foreach (var fld in cfgMsg.Config.ToFields()) Console.WriteLine("     " + fld);
            else
                Console.WriteLine($"   не разобралось: длина {cfg.Length}, ожидалось {HwscConfig.WireLength} (docs/PROTOCOL.md §4)");
        }

        Console.WriteLine("VALUES:");
        var val = await dev.RequestAsync(Cmd.GetValues, want: Cmd.RespValues);
        if (val is null) Console.WriteLine("   нет ответа");
        else
        {
            Console.WriteLine("   raw: " + Hex(val));
            if (HwscDecoder.Decode(Cmd.RespValues, val) is ValuesMessage valMsg)
                foreach (var fld in valMsg.Values.ToFields()) Console.WriteLine("     " + fld);
            else
                Console.WriteLine($"   не разобралось: длина {val.Length}, ожидалось {HwscValues.WireLength} (docs/PROTOCOL.md §5)");
        }
    }

    // ---------------------------------------------------------------- monitor
    static async Task Monitor(string address)
    {
        await using var dev = await BleLink.ConnectAsync(ParseAddr(address), ServiceFfe0);
        Console.WriteLine("Опрос VALUES раз в секунду (Ctrl+C для выхода)…");
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        while (!cts.IsCancellationRequested)
        {
            var val = await dev.RequestAsync(Cmd.GetValues, want: Cmd.RespValues);
            if (val is null)
                Console.WriteLine("  нет ответа");
            else if (HwscDecoder.Decode(Cmd.RespValues, val) is ValuesMessage msg)
                Console.WriteLine("  " + string.Join("  ", msg.Values.ToFields().Select(f => $"{f.Name}={f.Value}")));
            else
                Console.WriteLine("  не разобралось, raw: " + Hex(val));
            try { await Task.Delay(1000, cts.Token); } catch (TaskCanceledException) { }
        }
    }

    static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", " ").ToLowerInvariant();

    // ------------------------------------------------------------------- set
    static async Task Set(string[] args)
    {
        byte id = ParseByteArg(Arg(args, "--id"));
        byte[] payload;
        if (ArgOpt(args, "--float") is { } fs) payload = Payload.F32(float.Parse(fs, System.Globalization.CultureInfo.InvariantCulture));
        else if (ArgOpt(args, "--u8") is { } u8) payload = Payload.U8(Convert.ToInt32(u8, u8.StartsWith("0x") ? 16 : 10));
        else if (ArgOpt(args, "--u16") is { } u16) payload = Payload.U16(Convert.ToInt32(u16, u16.StartsWith("0x") ? 16 : 10));
        else if (ArgOpt(args, "--hex") is { } hx) payload = ParseHex(hx);
        else { Console.WriteLine("Укажите одно из: --float / --u8 / --u16 / --hex"); return; }

        await using var dev = await BleLink.ConnectAsync(ParseAddr(Arg(args, "--address")), ServiceFfe0);
        Console.WriteLine($"save_config id=0x{id:x2} payload={BitConverter.ToString(payload).Replace("-", " ")}");
        var resp = await dev.RequestAsync(id, payload, want: id);
        if (resp is not null && HwscDecoder.Decode(id, resp) is SaveAckMessage { Ok: true })
            Console.WriteLine("  OK (устройство подтвердило успех)");
        else
            Console.WriteLine("  ответ: " + (resp is null ? "нет ответа" : BitConverter.ToString(resp)));
    }

    // -------------------------------------------------------------- pass-change / pass-check
    static async Task PassChange(string[] args)
    {
        string oldPass = Arg(args, "--old");
        string newPass = Arg(args, "--new");
        var payload = Password.ChangePassPayload(oldPass, newPass);

        await using var dev = await BleLink.ConnectAsync(ParseAddr(Arg(args, "--address")), ServiceFfe0);
        Console.WriteLine("change_pass: старый и новый пароль (MD5-hex по 36 байт, см. docs/PROTOCOL.md §9)");
        var resp = await dev.RequestAsync(Cmd.ChangePass, payload, want: Cmd.RespChangePass);
        Report(Cmd.RespChangePass, resp);
    }

    static async Task PassCheck(string[] args)
    {
        string pass = Arg(args, "--pass");
        var payload = Password.CheckPassPayload(pass);

        await using var dev = await BleLink.ConnectAsync(ParseAddr(Arg(args, "--address")), ServiceFfe0);
        Console.WriteLine("check_pass");
        var resp = await dev.RequestAsync(Cmd.CheckPass, payload, want: Cmd.RespCheckPass);
        Report(Cmd.RespCheckPass, resp);
    }

    static void Report(byte respCmd, byte[]? resp)
    {
        if (resp is not null && HwscDecoder.Decode(respCmd, resp) is PassResultMessage { Ok: true })
            Console.WriteLine("  OK (пароль/операция подтверждены)");
        else
            Console.WriteLine("  ответ: " + (resp is null ? "нет ответа" : BitConverter.ToString(resp).Replace("-", " ")));
    }

    // ------------------------------------------------------------- утилиты
    static byte ParseByteArg(string s) => (byte)Convert.ToInt32(s, s.StartsWith("0x") ? 16 : 10);

    static byte[] ParseHex(string s)
    {
        var t = s.Replace(" ", "").Replace("-", "");
        var b = new byte[t.Length / 2];
        for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(t.Substring(i * 2, 2), 16);
        return b;
    }

    static ulong ParseAddr(string s)
    {
        var t = s.Replace(":", "").Replace("-", "").Trim();
        return Convert.ToUInt64(t, 16);
    }

    static string FmtAddr(ulong a)
    {
        var b = BitConverter.GetBytes(a);
        return $"{b[5]:X2}:{b[4]:X2}:{b[3]:X2}:{b[2]:X2}:{b[1]:X2}:{b[0]:X2}";
    }
}

/// <summary>Транспорт поверх WinRT BLE: подключение к сервису ffe0, приём кадров, запрос-ответ.</summary>
internal sealed class BleLink : IAsyncDisposable
{
    private readonly BluetoothLEDevice _device;
    private readonly GattCharacteristic _write;
    private readonly GattCharacteristic _notify;
    private readonly bool _writeNoResponse;
    private readonly FrameAssembler _assembler = new();
    private readonly object _assemblerLock = new();
    private readonly Channel<(byte cmd, byte[] payload)> _frames =
        Channel.CreateUnbounded<(byte, byte[])>();

    private BleLink(BluetoothLEDevice dev, GattCharacteristic write, GattCharacteristic notify, bool writeNoResponse)
    {
        _device = dev; _write = write; _notify = notify; _writeNoResponse = writeNoResponse;
        _notify.ValueChanged += OnValueChanged;
    }

    public static async Task<BleLink> ConnectAsync(ulong address, Guid service)
    {
        var dev = await BluetoothLEDevice.FromBluetoothAddressAsync(address)
                  ?? throw new InvalidOperationException("устройство не найдено");

        var sr = await dev.GetGattServicesForUuidAsync(service);
        if (sr.Status != GattCommunicationStatus.Success || sr.Services.Count == 0)
            throw new InvalidOperationException($"сервис ffe0 не найден ({sr.Status})");
        var svc = sr.Services[0];

        var cr = await svc.GetCharacteristicsAsync();
        if (cr.Status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"нет характеристик ({cr.Status})");

        GattCharacteristic? write = null, notify = null;
        foreach (var ch in cr.Characteristics)
        {
            var p = ch.CharacteristicProperties;
            if (write is null && (p.HasFlag(GattCharacteristicProperties.Write) ||
                                  p.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)))
                write = ch;
            if (notify is null && (p.HasFlag(GattCharacteristicProperties.Notify) ||
                                   p.HasFlag(GattCharacteristicProperties.Indicate)))
                notify = ch;
        }
        write ??= cr.Characteristics[0];
        notify ??= write;

        bool noResp = !write.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write) &&
                       write.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);

        var cccd = notify.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Indicate)
            ? GattClientCharacteristicConfigurationDescriptorValue.Indicate
            : GattClientCharacteristicConfigurationDescriptorValue.Notify;

        var link = new BleLink(dev, write, notify, noResp);
        var status = await notify.WriteClientCharacteristicConfigurationDescriptorAsync(cccd);
        if (status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"не удалось включить notify ({status})");

        Console.WriteLine($"  write → {write.Uuid} ({write.CharacteristicProperties})");
        Console.WriteLine($"  notify← {notify.Uuid} ({notify.CharacteristicProperties})");
        return link;
    }

    private void OnValueChanged(GattCharacteristic sender, GattValueChangedEventArgs e)
    {
        CryptographicBuffer.CopyToByteArray(e.CharacteristicValue, out var data);
        if (data is null || data.Length == 0) return;
        IReadOnlyList<HwscFrame> frames;
        lock (_assemblerLock) frames = _assembler.Feed(data);
        foreach (var f in frames)
        {
            if (f.BadChecksum) { Console.WriteLine($"  ! sum err (cmd=0x{f.Cmd:x2})"); continue; }
            _frames.Writer.TryWrite((f.Cmd, f.Payload));
        }
    }

    public async Task<byte[]?> RequestAsync(byte cmd, byte[]? payload = null, byte? want = null, int timeoutMs = 2500)
    {
        var frame = FrameCodec.Build(cmd, payload);
        Console.WriteLine("  → " + BitConverter.ToString(frame).Replace("-", " ").ToLowerInvariant());

        var ibuf = CryptographicBuffer.CreateFromByteArray(frame);
        var opt = _writeNoResponse ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse;
        var wr = await _write.WriteValueWithResultAsync(ibuf, opt);
        if (wr.Status != GattCommunicationStatus.Success)
            Console.WriteLine($"  ! ошибка записи: {wr.Status}");

        byte target = want ?? cmd;
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            while (await _frames.Reader.WaitToReadAsync(cts.Token))
            {
                while (_frames.Reader.TryRead(out var f))
                {
                    Console.WriteLine($"  ← cmd=0x{f.cmd:x2} payload={BitConverter.ToString(f.payload).Replace("-", " ").ToLowerInvariant()}");
                    if (f.cmd == target) return f.payload;
                }
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        try { _notify.ValueChanged -= OnValueChanged; } catch { }
        try
        {
            await _notify.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.None);
        }
        catch { }
        _device.Dispose();
    }
}
