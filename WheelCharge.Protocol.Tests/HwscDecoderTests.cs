using System.Text;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>Диспетч HwscDecoder.Decode по CMD (docs/PROTOCOL.md §3).</summary>
public class HwscDecoderTests
{
    [Fact]
    public void Decode_FwVer_YieldsVersionString()
    {
        var raw = Encoding.UTF8.GetBytes("1.2.3\0\0");
        var msg = HwscDecoder.Decode(Cmd.FwVerResp, raw);

        var fw = Assert.IsType<FwVersionMessage>(msg);
        Assert.Equal("1.2.3", fw.Version);
        Assert.Same(raw, fw.RawPayload);
    }

    [Fact]
    public void Decode_RespSn_YieldsRawSerial()
    {
        var raw = new byte[] { 0xAA, 0xBB, 0xCC };
        var msg = HwscDecoder.Decode(Cmd.RespSn, raw);

        var sn = Assert.IsType<SerialNumberMessage>(msg);
        Assert.Equal(raw, sn.Serial);
    }

    [Fact]
    public void Decode_RespConfig_ParsesHwscConfig()
    {
        var raw = new byte[HwscConfig.WireLength];
        raw[16] = 7;   // U5
        var msg = HwscDecoder.Decode(Cmd.RespConfig, raw);

        var cfg = Assert.IsType<ConfigMessage>(msg);
        Assert.Equal(7, cfg.Config.U5);
        Assert.Same(raw, cfg.RawPayload);
    }

    [Fact]
    public void Decode_RespValues_ParsesHwscValues()
    {
        var raw = new byte[HwscValues.WireLength];
        raw[36] = 0;   // OutputOn: 0 = замкнут = включён (живой захват, см. HwscValuesModelTests)
        var msg = HwscDecoder.Decode(Cmd.RespValues, raw);

        var vals = Assert.IsType<ValuesMessage>(msg);
        Assert.True(vals.Values.OutputOn);
    }

    [Theory]
    [InlineData(0x07)]
    [InlineData(0x1A)]
    [InlineData(0x30)]
    public void Decode_SaveConfigIdRange_YieldsSaveAck(byte id)
    {
        var raw = new byte[] { 0x00, Cmd.SaveOkStatus };   // статус на индексе 1
        var msg = HwscDecoder.Decode(id, raw);

        var ack = Assert.IsType<SaveAckMessage>(msg);
        Assert.Equal(id, ack.Id);
        Assert.True(ack.Ok);
    }

    [Fact]
    public void Decode_SaveAck_LiveOneByteOkStatus_IsOk()
    {
        // Замок на живой захват 13.08.2026: запись уставки 134 → 125 В подтверждена кадром
        // `03 07 01 08` — эхо id и ОДИН байт 0x01. Прежняя проверка payload[1]==0x02 объявила
        // удачную запись неподтверждённой.
        var ack = Assert.IsType<SaveAckMessage>(HwscDecoder.Decode(0x07, new byte[] { Cmd.OkStatus }));

        Assert.Equal(0x07, ack.Id);
        Assert.True(ack.Ok);
        Assert.False(Assert.IsType<SaveAckMessage>(HwscDecoder.Decode(0x07, new byte[] { 0x00 })).Ok);
    }

    [Fact]
    public void Decode_SaveAck_StatusAtIndexZero_IsNotOk()
    {
        // байт 0x02 на неверном месте (индекс 0) не должен читаться как успех
        var raw = new byte[] { Cmd.SaveOkStatus, 0x00 };
        var msg = HwscDecoder.Decode(0x1A, raw);

        var ack = Assert.IsType<SaveAckMessage>(msg);
        Assert.False(ack.Ok);
    }

    [Theory]
    [InlineData(0x04)]  // RespCheckPass
    [InlineData(0x06)]  // RespChangePass
    public void Decode_PassAck_ReadsStatusAtIndexOne(byte cmd)
    {
        var ok = HwscDecoder.Decode(cmd, new byte[] { 0x00, Cmd.SaveOkStatus });
        var fail = HwscDecoder.Decode(cmd, new byte[] { 0x00, 0x04 });

        Assert.True(Assert.IsType<PassResultMessage>(ok).Ok);
        Assert.False(Assert.IsType<PassResultMessage>(fail).Ok);
    }

    [Theory]
    [InlineData(0x0A)]  // RespConfig и одновременно id save_config
    [InlineData(0x0C)]  // RespValues и одновременно id save_config
    public void Decode_ConfigOrValuesCmd_WrongLength_FallsBackToSaveAck(byte cmd)
    {
        // коллизия кодов (docs/PROTOCOL.md §3): короткое тело — это ack записи, не структура;
        // раньше здесь летел ArgumentException из Parse
        var raw = new byte[] { 0x00, Cmd.SaveOkStatus };
        var msg = HwscDecoder.Decode(cmd, raw);

        var ack = Assert.IsType<SaveAckMessage>(msg);
        Assert.Equal(cmd, ack.Id);
        Assert.True(ack.Ok);
    }

    [Fact]
    public void Decode_Cmd0x0C_46Bytes_IsValues_1Byte_IsSaveAck()
    {
        // Явная коллизия из поручения владельца: 0x0C — и RespValues (46 байт телеметрии), и
        // эхо save_config(OutputOnId) (тело живого прибора — один байт статуса). Разбор не
        // должен путать одно с другим на одном и том же коде.
        var values = HwscDecoder.Decode(0x0C, new byte[HwscValues.WireLength]);
        Assert.IsType<ValuesMessage>(values);

        var ack = HwscDecoder.Decode(0x0C, new byte[] { Cmd.OkStatus });
        var saveAck = Assert.IsType<SaveAckMessage>(ack);
        Assert.True(saveAck.Ok);
    }

    [Fact]
    public void Decode_RespConfig_AcceptsLiveShortWireLength_101Bytes()
    {
        // Живой захват 13.08.2026 (`tps_2.0.1`): CONFIG у этой прошивки — 101 байт, не 103.
        // Прежде разбор ждал ровно WireLength и уводил живой ответ в SaveAck.
        var raw = new byte[HwscConfig.ShortWireLength];
        raw[16] = 7;   // U5, тот же смещённый флаг, что и в 103-байтном тесте выше
        var msg = HwscDecoder.Decode(Cmd.RespConfig, raw);

        var cfg = Assert.IsType<ConfigMessage>(msg);
        Assert.Equal(7, cfg.Config.U5);
    }

    [Fact]
    public void Decode_NeverThrows_OnAnyCmdWithAnyShortPayload()
    {
        foreach (var len in new[] { 0, 1, 2, 5 })
            for (int cmd = 0; cmd <= 0xFF; cmd++)
                HwscDecoder.Decode((byte)cmd, new byte[len]);   // не должно бросить
    }

    [Fact]
    public void Decode_UnrecognizedCmd_YieldsUnknownWithRawPayload()
    {
        var raw = new byte[] { 1, 2, 3 };
        var msg = HwscDecoder.Decode(0xFE, raw);

        var unk = Assert.IsType<UnknownMessage>(msg);
        Assert.Equal(0xFE, unk.Cmd);
        Assert.Same(raw, unk.RawPayload);
    }
}
