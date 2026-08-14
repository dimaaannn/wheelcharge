using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>Запись настроек: конвертация значения в байты для BT (save_config payload).</summary>
public class PayloadTests
{
    [Fact]
    public void F32_ProducesLittleEndian4Bytes()
    {
        // 72.0f = 0x42900000 → LE: 00 00 90 42
        Assert.Equal(new byte[] { 0x00, 0x00, 0x90, 0x42 }, Payload.F32(72.0f));
    }

    [Fact]
    public void U8_ProducesSingleByte()
    {
        Assert.Equal(new byte[] { 0x01 }, Payload.U8(1));
        Assert.Equal(new byte[] { 0xFF }, Payload.U8(0xFF));
        Assert.Equal(new byte[] { 0x2A }, Payload.U8(0x12A)); // усечение до байта
    }

    [Fact]
    public void U16_ProducesLittleEndian2Bytes()
    {
        Assert.Equal(new byte[] { 0xE8, 0x03 }, Payload.U16(1000)); // 1000 = 0x03E8
    }

    [Fact]
    public void Utf8_EncodesString()
    {
        Assert.Equal(new byte[] { 0x31, 0x32, 0x33, 0x34 }, Payload.Utf8("1234"));
    }

    [Fact]
    public void SaveConfig_FloatSetting_BuildsExpectedWireFrame()
    {
        // save_config(id=0x12, 72.0f): кадр [LEN][CMD][4 байта LE][CHK]
        byte id = 0x12;
        var frame = FrameCodec.Build(id, Payload.F32(72.0f));

        byte chk = unchecked((byte)(0x12 + 0x00 + 0x00 + 0x90 + 0x42));
        Assert.Equal(new byte[] { 0x06, 0x12, 0x00, 0x00, 0x90, 0x42, chk }, frame);
    }

    [Fact]
    public void SaveConfig_Uint8Setting_BuildsExpectedWireFrame()
    {
        // например включение выхода: save_config(id=0x07, 1)
        var frame = FrameCodec.Build(0x07, Payload.U8(1));
        // LEN=3, CMD=07, PAYLOAD=01, CHK=(07+01)=08
        Assert.Equal(new byte[] { 0x03, 0x07, 0x01, 0x08 }, frame);
    }
}
