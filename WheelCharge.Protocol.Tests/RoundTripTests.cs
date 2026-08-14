using System.Collections.Generic;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>
/// Полный цикл: настройка → байты для BT → (эхо устройства) → разбор обратно.
/// Проверяет, что запись значения и последующее чтение согласованы.
/// </summary>
public class RoundTripTests
{
    [Fact]
    public void FloatSetting_ToBytes_AndBack()
    {
        const byte id = 0x1A;
        const float value = 72.5f;

        // 1) настройка → кадр для BT
        var frame = FrameCodec.Build(id, Payload.F32(value));

        // 2) устройство/приёмник разбирает тот же кадр
        var buf = new List<byte>(frame);
        Assert.True(FrameCodec.TryParse(buf, out var cmd, out var payload, out var bad));
        Assert.False(bad);
        Assert.Equal(id, cmd);

        // 3) полезная нагрузка декодируется в исходный float
        Assert.Equal(4, payload.Length);
        Assert.Equal(value, FrameCodec.ReadF32LE(payload, 0), 3);
    }

    [Fact]
    public void GetValuesRequest_ThenParseResponse()
    {
        // запрос телеметрии
        var req = FrameCodec.Build(Cmd.GetValues);
        Assert.Equal(new byte[] { 0x02, 0x06, 0x06 }, req);

        // синтетический ответ 0x0C и его разбор
        var body = new List<byte>();
        foreach (var v in new[] { 84.0f, 12.3f, 1000f, 0f, 0f, 0f, 0f, 0f, 0.97f })
            body.AddRange(FrameCodec.WriteF32LE(v));
        body.Add(1);
        body.AddRange(FrameCodec.WriteF32LE(48.0f));
        body.AddRange(FrameCodec.WriteF32LE(0.9f));
        body.Add(0);
        var resp = FrameCodec.Build(Cmd.RespValues, body.ToArray());

        var buf = new List<byte>(resp);
        Assert.True(FrameCodec.TryParse(buf, out var cmd, out var payload, out _));
        Assert.Equal(Cmd.RespValues, cmd);

        var values = HwscValues.Parse(payload);
        Assert.Equal(84.0f, values.InputVoltage);
        Assert.Equal(1000f, values.InputFrequency);
        Assert.Equal(48.0f, values.ChargedAmpHours);
    }

    [Fact]
    public void SaveConfigAck_IsRecognized()
    {
        // устройство подтверждает запись: эхо id + тело 2 байта, статус на индексе 1
        // (разбор кадра отдаёт [CMD,payload…], статус — индекс 2 массива = payload[1], docs/PROTOCOL.md §3)
        const byte id = 0x1A;
        var ack = FrameCodec.Build(id, new byte[] { 0x00, Cmd.SaveOkStatus });

        var buf = new List<byte>(ack);
        Assert.True(FrameCodec.TryParse(buf, out var cmd, out var payload, out _));
        Assert.Equal(id, cmd);
        Assert.Equal(2, payload.Length);
        Assert.Equal(Cmd.SaveOkStatus, payload[1]);
    }
}
