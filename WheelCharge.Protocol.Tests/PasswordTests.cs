using System.Collections.Generic;
using System.Text;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>Передача и смена пароля (docs/PROTOCOL.md §9).</summary>
public class PasswordTests
{
    [Fact]
    public void Md5Hex_KnownVector()
    {
        // MD5("1234") = 81dc9bdb52d04dc20036dbd8313ed055
        Assert.Equal("81dc9bdb52d04dc20036dbd8313ed055", Password.Md5Hex("1234"));
        Assert.Equal(32, Password.Md5Hex("что угодно").Length);
    }

    [Fact]
    public void CheckPass_Payload_IsMd5HexPlusNull()
    {
        // Замок на грех 13.08.2026: слался открытый текст, прибор ждал MD5-hex (docs/PROTOCOL.md §9).
        var p = Password.CheckPassPayload("abc");

        Assert.Equal(33, p.Length);                                   // 32 hex + завершающий 0
        // ВЕРХНИЙ регистр — замок на находку 13.08.2026: строчный hex прибор отвергает (00),
        // верхний принимает (01). Проверено перебором семи упаковок на живом приборе.
        Assert.Equal(Password.Md5Hex("abc").ToUpperInvariant(), Encoding.ASCII.GetString(p, 0, 32));
        Assert.Equal(0x00, p[32]);
        Assert.DoesNotContain(Encoding.ASCII.GetBytes("abc"), b => p[0] == b && p[1] == 0x62);   // не открытый текст
    }

    [Fact]
    public void CheckPass_Frame_IsWellFormed()
    {
        var frame = FrameCodec.Build(Cmd.CheckPass, Password.CheckPassPayload("abc"));

        Assert.Equal(0x23, frame[0]);        // LEN = payload(33) + 2 = 35
        Assert.Equal(Cmd.CheckPass, frame[1]);
        Assert.Equal(36, frame.Length);      // LEN + тело + CHK
        Assert.Equal(FrameCodec.Checksum(Cmd.CheckPass, Password.CheckPassPayload("abc")), frame[^1]);
    }

    [Fact]
    public void ChangePass_Payload_Is72Bytes_TwoMd5FieldsPaddedTo36()
    {
        var p = Password.ChangePassPayload("old", "newpass");
        Assert.Equal(72, p.Length);

        var md5Old = Encoding.ASCII.GetBytes(Password.Md5Hex("old"));   // 32 байта
        var md5New = Encoding.ASCII.GetBytes(Password.Md5Hex("newpass"));

        // поле 1: [0..31] = md5(old), [32..35] = 0x00
        for (int i = 0; i < 32; i++) Assert.Equal(md5Old[i], p[i]);
        for (int i = 32; i < 36; i++) Assert.Equal(0, p[i]);

        // поле 2: [36..67] = md5(new), [68..71] = 0x00
        for (int i = 0; i < 32; i++) Assert.Equal(md5New[i], p[36 + i]);
        for (int i = 68; i < 72; i++) Assert.Equal(0, p[i]);
    }

    [Fact]
    public void ChangePass_Frame_HasCmd03AndLen74()
    {
        var frame = FrameCodec.Build(Cmd.ChangePass, Password.ChangePassPayload("a", "b"));
        Assert.Equal(0x4A, frame[0]);      // LEN = 72 + 2 = 74
        Assert.Equal(Cmd.ChangePass, frame[1]);
        Assert.Equal(1 + 74, frame.Length);
    }

    [Fact]
    public void ChangePass_AckRecognized()
    {
        // устройство: ответ cmd 0x06, тело 2 байта — статус на индексе 1, не 0
        // (разбор кадра отдаёт [CMD,payload…], статус — индекс 2 массива = payload[1])
        var ack = FrameCodec.Build(Cmd.RespChangePass, new byte[] { 0x00, Cmd.SaveOkStatus });
        var buf = new List<byte>(ack);
        Assert.True(FrameCodec.TryParse(buf, out var cmd, out var payload, out _));
        Assert.Equal(Cmd.RespChangePass, cmd);
        Assert.Equal(2, payload.Length);
        Assert.Equal(Cmd.SaveOkStatus, payload[1]);
    }
}
