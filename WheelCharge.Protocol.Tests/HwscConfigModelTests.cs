using System.Collections.Generic;
using System.Text;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>Round-trip bytes→HwscConfig (docs/PROTOCOL.md §4): точная раскладка, строки — NUL-обрезка.</summary>
public class HwscConfigModelTests
{
    /// <summary>Собирает эталонный 103-байтовый CONFIG строго по порядку полей §4.</summary>
    private static byte[] BuildConfig()
    {
        var b = new List<byte>();
        void F32(float v) => b.AddRange(FrameCodec.WriteF32LE(v));
        void U8(byte v) => b.Add(v);
        void U16(int v) => b.AddRange(FrameCodec.WriteU16LE(v));
        void Str(string s, int n)
        {
            var raw = Encoding.UTF8.GetBytes(s);
            for (int i = 0; i < n; i++) b.Add(i < raw.Length ? raw[i] : (byte)0);
        }

        F32(84.123456f); F32(120.0f); F32(41.0f); F32(58.5f);   // 1..4
        U8(1);                                                  // 5
        F32(72.0f); F32(10.0f); F32(0.5f); F32(100.0f); F32(0.25f); F32(3.3f); // 6..11
        U8(0);                                                  // 12
        F32(12.0f);                                             // 13
        U8(2); U8(3); U8(4); U8(5); U8(6); U8(7);               // 14..19
        Str("HW Smart Charger", 23);                            // 20
        U8(8);                                                  // 21
        F32(1.5f); F32(2.5f);                                   // 22..23
        U8(9); U8(10); U8(11);                                  // 24..26
        U16(1000); U16(2000);                                   // 27..28
        Str("SN12345", 8);                                      // 29
        U8(12); U8(13); U8(14); U8(15);                         // 30..33
        return b.ToArray();
    }

    [Fact]
    public void Reference_Config_Is103Bytes()
    {
        Assert.Equal(103, BuildConfig().Length);
        Assert.Equal(103, HwscConfig.WireLength);
    }

    [Fact]
    public void Parse_RoundTrips_FloatFieldsExactly_NoRounding()
    {
        var cfg = HwscConfig.Parse(BuildConfig());
        Assert.Equal(84.123456f, cfg.F1);   // сырой float — без округления
        Assert.Equal(1.5f, cfg.F22);
    }

    [Fact]
    public void Parse_Uint8FlagAtOffset16()
    {
        var cfg = HwscConfig.Parse(BuildConfig());
        Assert.Equal((byte)1, cfg.U5);
    }

    [Fact]
    public void Parse_Str20_RawBytes_AndTrimmedProperty()
    {
        var cfg = HwscConfig.Parse(BuildConfig());
        Assert.Equal(23, cfg.S20Raw.Length);
        Assert.Equal("HW Smart Charger", cfg.S20);
        Assert.Equal(0, cfg.S20Raw[cfg.S20Raw.Length - 1]);   // хвост поля — NUL-паддинг
    }

    [Fact]
    public void Parse_Str29_RawBytes_AndTrimmedProperty()
    {
        var cfg = HwscConfig.Parse(BuildConfig());
        Assert.Equal(8, cfg.S29Raw.Length);
        Assert.Equal("SN12345", cfg.S29);
    }

    [Fact]
    public void Parse_Uint16Fields()
    {
        var cfg = HwscConfig.Parse(BuildConfig());
        Assert.Equal((ushort)1000, cfg.U27);
        Assert.Equal((ushort)2000, cfg.U28);
    }

    [Fact]
    public void Parse_LastField()
    {
        var cfg = HwscConfig.Parse(BuildConfig());
        Assert.Equal((byte)15, cfg.U33);
    }

    [Fact]
    public void Parse_WrongLength_Throws()
    {
        Assert.Throws<System.ArgumentException>(() => HwscConfig.Parse(new byte[20]));
    }

    [Fact]
    public void ToFields_YieldsThirtyThreeNamedFields()
    {
        var fields = HwscConfig.Parse(BuildConfig()).ToFields();
        Assert.Equal(33, fields.Count);
        Assert.Equal("F1", fields[0].Name);
        Assert.Equal("U33", fields[32].Name);
        Assert.Equal(102, fields[32].Offset);
    }
}
