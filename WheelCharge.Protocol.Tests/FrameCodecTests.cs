using System.Collections.Generic;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

public class FrameCodecTests
{
    [Fact]
    public void Build_EmptyPayload_HasLenCmdChk()
    {
        // get_values (0x06, без тела) → LEN=2, CMD=6, CHK=6
        var f = FrameCodec.Build(Cmd.GetValues);
        Assert.Equal(new byte[] { 0x02, 0x06, 0x06 }, f);
    }

    [Fact]
    public void Build_LenIsPayloadPlusTwo()
    {
        var f = FrameCodec.Build(0x10, new byte[] { 1, 2, 3 });
        Assert.Equal(3 + 2, f[0]);          // LEN = payload + CMD + CHK
        Assert.Equal(1 + f[0], f.Length);   // общий размер = 1(LEN) + LEN
    }

    [Fact]
    public void Build_PayloadAtLimit_Succeeds()
    {
        var f = FrameCodec.Build(0x10, new byte[FrameCodec.MaxPayloadLength]);
        Assert.Equal(255, f[0]);   // LEN = 253 + 2, влезает ровно в байт
    }

    [Fact]
    public void Build_PayloadOverLimit_ThrowsArgumentException()
    {
        var oversized = new byte[FrameCodec.MaxPayloadLength + 1];
        Assert.Throws<ArgumentException>(() => FrameCodec.Build(0x10, oversized));
    }

    [Fact]
    public void Build_FwVerRequest_UsesCmd0x01_NotResponseCode0x02()
    {
        // капкан-замок: rx=2×tx (docs/PROTOCOL.md §3) — запрос версии ПО шлётся 0x01, ответ придёт 0x02
        var f = FrameCodec.Build(Cmd.FwVerReq);
        Assert.Equal(new byte[] { 0x02, 0x01, 0x01 }, f);
        Assert.NotEqual(Cmd.FwVerResp, Cmd.FwVerReq);
    }

    [Fact]
    public void Checksum_IsCmdPlusPayloadMod256_LenExcluded()
    {
        byte cmd = 0x20;
        var payload = new byte[] { 0xF0, 0x30, 0x05 };
        byte expected = unchecked((byte)(0x20 + 0xF0 + 0x30 + 0x05)); // = 0x45
        Assert.Equal(expected, FrameCodec.Checksum(cmd, payload));
        var f = FrameCodec.Build(cmd, payload);
        Assert.Equal(expected, f[^1]);
    }

    [Fact]
    public void TryParse_FullFrame_ReturnsCmdAndPayload()
    {
        var payload = new byte[] { 10, 20, 30, 40 };
        var frame = FrameCodec.Build(Cmd.RespConfig, payload);
        var buf = new List<byte>(frame);

        bool ok = FrameCodec.TryParse(buf, out var cmd, out var got, out var bad);

        Assert.True(ok);
        Assert.False(bad);
        Assert.Equal(Cmd.RespConfig, cmd);
        Assert.Equal(payload, got);
        Assert.Empty(buf); // буфер полностью израсходован
    }

    [Fact]
    public void TryParse_Incomplete_ReturnsFalse_KeepsBuffer()
    {
        var frame = FrameCodec.Build(0x0C, new byte[] { 1, 2, 3, 4 });
        var buf = new List<byte>();
        // скармливаем всё кроме последнего байта
        for (int i = 0; i < frame.Length - 1; i++) buf.Add(frame[i]);

        bool ok = FrameCodec.TryParse(buf, out _, out _, out _);

        Assert.False(ok);
        Assert.Equal(frame.Length - 1, buf.Count); // ничего не снято
    }

    [Fact]
    public void TryParse_BadChecksum_FlaggedButConsumed()
    {
        var frame = FrameCodec.Build(0x0C, new byte[] { 1, 2, 3, 4 });
        frame[^1] ^= 0xFF; // портим сумму
        var buf = new List<byte>(frame);

        bool ok = FrameCodec.TryParse(buf, out var cmd, out _, out var bad);

        Assert.True(ok);           // кадр распознан по длине
        Assert.True(bad);          // но сумма не сошлась
        Assert.Equal(0x0C, cmd);
        Assert.Empty(buf);         // и всё равно снят из буфера
    }

    [Fact]
    public void TryParse_ByteByByteStream_AssemblesExactlyOneFrame()
    {
        var frame = FrameCodec.Build(Cmd.RespValues, new byte[] { 9, 8, 7 });
        var buf = new List<byte>();
        int frames = 0;
        foreach (var b in frame)
        {
            buf.Add(b);
            while (FrameCodec.TryParse(buf, out _, out _, out _)) frames++;
        }
        Assert.Equal(1, frames);
        Assert.Empty(buf);
    }

    [Fact]
    public void TryParse_TwoBackToBackFrames_BothExtracted()
    {
        var f1 = FrameCodec.Build(Cmd.RespValues, new byte[] { 1 });
        var f2 = FrameCodec.Build(Cmd.RespConfig, new byte[] { 2, 3 });
        var buf = new List<byte>();
        buf.AddRange(f1);
        buf.AddRange(f2);

        Assert.True(FrameCodec.TryParse(buf, out var c1, out var p1, out _));
        Assert.True(FrameCodec.TryParse(buf, out var c2, out var p2, out _));
        Assert.False(FrameCodec.TryParse(buf, out _, out _, out _));

        Assert.Equal(Cmd.RespValues, c1);
        Assert.Equal(new byte[] { 1 }, p1);
        Assert.Equal(Cmd.RespConfig, c2);
        Assert.Equal(new byte[] { 2, 3 }, p2);
    }

    [Fact]
    public void TryParse_ZeroLengthByte_IsDroppedAsGarbage()
    {
        // ведущий мусорный 0x00 снимается, и кадр за ним читается ТЕМ ЖЕ вызовом —
        // иначе последний ответ прибора завис бы в буфере до следующей порции приёма
        var buf = new List<byte> { 0x00, 0x02, 0x06, 0x06 };
        Assert.True(FrameCodec.TryParse(buf, out var cmd, out _, out _));
        Assert.Equal(Cmd.GetValues, cmd);
        Assert.Empty(buf);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(72.0f)]
    [InlineData(-3.5f)]
    [InlineData(48.55f)]
    public void F32_LittleEndian_RoundTrips(float v)
    {
        var b = FrameCodec.WriteF32LE(v);
        Assert.Equal(4, b.Length);
        Assert.Equal(v, FrameCodec.ReadF32LE(b, 0), 3);
    }

    [Fact]
    public void F32_IsLittleEndian_ByteOrder()
    {
        // 1.0f = 0x3F800000 → LE байты 00 00 80 3F
        var b = FrameCodec.WriteF32LE(1.0f);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x80, 0x3F }, b);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(258)]
    [InlineData(65535)]
    public void U16_LittleEndian_RoundTrips(int v)
    {
        var b = FrameCodec.WriteU16LE(v);
        Assert.Equal(new byte[] { (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF) }, b);
        Assert.Equal((ushort)v, FrameCodec.ReadU16LE(b, 0));
    }
}
