using System.Collections.Generic;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>Round-trip bytes→HwscValues (docs/PROTOCOL.md §5): точная раскладка, сырой float без округления.</summary>
public class HwscValuesModelTests
{
    private static byte[] BuildValues(float[] f9, byte u9, float f10, float f11, byte u12)
    {
        var b = new List<byte>();
        foreach (var v in f9) b.AddRange(FrameCodec.WriteF32LE(v));
        b.Add(u9);
        b.AddRange(FrameCodec.WriteF32LE(f10));
        b.AddRange(FrameCodec.WriteF32LE(f11));
        b.Add(u12);
        return b.ToArray();
    }

    [Fact]
    public void Parse_WireLength_Is46()
    {
        Assert.Equal(46, HwscValues.WireLength);
    }

    [Fact]
    public void Parse_RoundTrips_AllFieldsExactly()
    {
        var raw = BuildValues(
            new[] { 72.123456f, 10.5f, 757f, 21.5f, 22.5f, 84.1f, 10.2f, 0.63f, 0.98f },
            u9: 0, f10: 48.0f, f11: 1.23456f, u12: 3);   // 0 = замкнут = включён (живой захват, см. ниже)

        var v = HwscValues.Parse(raw);

        Assert.Equal(72.123456f, v.InputVoltage);   // сырой float — без округления
        Assert.Equal(10.5f, v.InputCurrent);
        Assert.Equal(757f, v.InputFrequency);
        Assert.Equal(21.5f, v.Temperature);
        Assert.Equal(22.5f, v.Temperature1);
        Assert.Equal(84.1f, v.OutputVoltage);
        Assert.Equal(10.2f, v.OutputCurrent);
        Assert.Equal(0.63f, v.CurrentControlPercent);
        Assert.Equal(0.98f, v.Efficiency);
        Assert.True(v.OutputOn);
        Assert.Equal(48.0f, v.ChargedAmpHours);
        Assert.Equal(1.23456f, v.ChargedWattHours);
        Assert.Equal((byte)3, v.ModuleCount);
    }

    [Theory]
    // Живой захват (владелец сверил с родным приложением): байт 0x01 на смещении 36 пришёл
    // в момент, когда выход был подтверждённо ВЫКЛЮЧЕН → 1 = разомкнут/выключено,
    // 0 = замкнут/включено. Прежняя трактовка "1 = включено" была перевёрнута.
    [InlineData((byte)0, true)]
    [InlineData((byte)1, false)]
    [InlineData((byte)7, false)]  // любое не-0 — не замкнут, безопасный дефолт "выключено"
    public void Parse_OutputOn_OnlyByteZeroIsTrue(byte wireValue, bool expected)
    {
        var raw = BuildValues(new float[9], wireValue, 0, 0, 0);

        Assert.Equal(expected, HwscValues.Parse(raw).OutputOn);
    }

    [Fact]
    public void Parse_LiveByteOneAtOffset36_MeansOutputIsOff()
    {
        // Замок как отдельный факт, а не только строка теории: живой захват показал байт 0x01
        // на смещении 36 в момент, когда владелец подтвердил "выход выключен". Числа — из
        // живого дампа, не из рассуждений.
        var raw = BuildValues(new float[9], u9: 1, f10: 0, f11: 0, u12: 0);

        Assert.False(HwscValues.Parse(raw).OutputOn);
    }

    [Fact]
    public void InputPower_OutputPower_AreComputedAsProducts()
    {
        var raw = BuildValues(
            new[] { 72.0f, 2.0f, 0f, 0f, 0f, 84.0f, 1.5f, 0f, 0f },
            u9: 0, f10: 0, f11: 0, u12: 0);

        var v = HwscValues.Parse(raw);

        Assert.Equal(144.0f, v.InputPower);   // InputVoltage × InputCurrent
        Assert.Equal(126.0f, v.OutputPower);  // OutputVoltage × OutputCurrent
    }

    [Fact]
    public void Parse_WrongLength_Throws()
    {
        Assert.Throws<System.ArgumentException>(() => HwscValues.Parse(new byte[10]));
    }

    [Fact]
    public void ToFields_YieldsThirteenNamedFields()
    {
        var raw = BuildValues(new float[9], 0, 0, 0, 0);
        var fields = HwscValues.Parse(raw).ToFields();

        Assert.Equal(13, fields.Count);
        Assert.Equal("InputVoltage", fields[0].Name);
        Assert.Equal("ModuleCount", fields[12].Name);
        Assert.Equal(45, fields[12].Offset);
    }

    [Fact]
    public void ToFields_CarryUnits_ForPhysicalQuantities()
    {
        var raw = BuildValues(new float[9], 0, 0, 0, 0);
        var fields = HwscValues.Parse(raw).ToFields();

        Assert.Equal("В", fields[0].Unit);    // InputVoltage
        Assert.Equal("Гц", fields[2].Unit);   // InputFrequency
        Assert.Equal("°C", fields[3].Unit);   // Temperature
        Assert.Equal("%", fields[8].Unit);    // Efficiency
        Assert.Equal("Ач", fields[10].Unit);  // ChargedAmpHours
        Assert.Equal("Втч", fields[11].Unit); // ChargedWattHours
        Assert.Equal("", fields[9].Unit);     // OutputOn — не физическая величина
    }

    [Fact]
    public void ToFields_OffsetsMatchWireLayout()
    {
        // раскладка §5: 9×f32 @0,4,..32; u8 @36; f32 @37; f32 @41; u8 @45
        var raw = BuildValues(new float[9], 0, 0, 0, 0);
        var fields = HwscValues.Parse(raw).ToFields();

        Assert.Equal(0, fields[0].Offset);
        Assert.Equal(36, fields[9].Offset);
        Assert.Equal(37, fields[10].Offset);
        Assert.Equal(41, fields[11].Offset);
        Assert.Equal(45, fields[12].Offset);
    }
}
