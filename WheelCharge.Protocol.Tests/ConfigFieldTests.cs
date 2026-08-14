using System;
using System.Collections.Generic;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>
/// Механизм <see cref="ConfigField"/>: вид на проводе (<see cref="ConfigFieldKind"/>) решает
/// длину сериализации при записи и проверяется при чтении — поля CONFIG разной породы
/// (docs/FIELD-MAP-CONFIG.md §2: f32/u8/u16/строка), и вера "всегда float32" отправляет мусор
/// туда, где прибор ждёт один байт. Каталог реальных полей не входит в эту задачу — docs/LIB-DESIGN.md.
/// </summary>
public class ConfigFieldTests
{
    /// <summary>103-байтовый CONFIG: offset 0 — float (F1), offset 16 — u8 (U5), offset 87 — u16 (U27).</summary>
    private static byte[] BuildConfig(float f1 = 0, byte u5 = 0, ushort u27 = 0)
    {
        var b = new List<byte>();
        void F32(float v) => b.AddRange(FrameCodec.WriteF32LE(v));
        void U8(byte v) => b.Add(v);
        void U16(int v) => b.AddRange(FrameCodec.WriteU16LE(v));
        void Str(int n) { for (int i = 0; i < n; i++) b.Add(0); }

        F32(f1); F32(0); F32(0); F32(0);
        U8(u5);
        F32(0); F32(0); F32(0); F32(0); F32(0); F32(0);
        U8(0);
        F32(0);
        U8(0); U8(0); U8(0); U8(0); U8(0); U8(0);
        Str(23);
        U8(0);
        F32(0); F32(0);
        U8(0); U8(0); U8(0);
        U16(u27); U16(0);
        Str(8);
        U8(0); U8(0); U8(0); U8(0);
        return b.ToArray();
    }

    private static ConfigField F32Field(int offset = 0) => new(Id: 0x12, Name: "F1-как-величина", Unit: "В", ConfigOffset: offset, Kind: ConfigFieldKind.F32);
    private static ConfigField U8Field(int offset = 16) => new(Id: 0x20, Name: "U5-как-флаг", Unit: "", ConfigOffset: offset, Kind: ConfigFieldKind.U8);
    private static ConfigField U16Field(int offset = 87) => new(Id: 0x27, Name: "U27-как-мощность", Unit: "Вт", ConfigOffset: offset, Kind: ConfigFieldKind.U16);
    private static ConfigField StrField(int offset = 52) => new(Id: 0x1E, Name: "BLE-имя", Unit: "", ConfigOffset: offset, Kind: ConfigFieldKind.Str);

    // ------------------------------------------------------------ ReadFrom: поиск по смещению

    [Fact]
    public void ReadFrom_FindsFloatFieldByOffset()
    {
        var cfg = HwscConfig.Parse(BuildConfig(f1: 72.5f));

        Assert.Equal(72.5f, F32Field().ReadFrom(cfg));
    }

    [Fact]
    public void ReadFrom_FindsFieldAtNonZeroOffset()
    {
        // offset 42 = F13 (§4) — тоже float, но не первое поле; доказывает, что механизм
        // ищет по смещению, а не по позиции в списке параметров записи.
        var field = F32Field(offset: 42);
        var cfg = HwscConfig.Parse(BuildConfig());

        Assert.Equal(0f, field.ReadFrom(cfg));
    }

    [Fact]
    public void ReadFrom_U8Field_ReadsWholeByteAsFloat()
    {
        var cfg = HwscConfig.Parse(BuildConfig(u5: 42));

        Assert.Equal(42f, U8Field().ReadFrom(cfg));
    }

    [Fact]
    public void ReadFrom_U16Field_ReadsAsFloat()
    {
        var cfg = HwscConfig.Parse(BuildConfig(u27: 2000));

        Assert.Equal(2000f, U16Field().ReadFrom(cfg));
    }

    [Fact]
    public void ReadFrom_UnknownOffset_Throws()
    {
        var field = new ConfigField(Id: 0x12, Name: "Несуществующее", Unit: "", ConfigOffset: 9999, Kind: ConfigFieldKind.F32);
        var cfg = HwscConfig.Parse(BuildConfig());

        Assert.Throws<ArgumentException>(() => field.ReadFrom(cfg));
    }

    [Fact]
    public void ReadFrom_NullConfig_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => F32Field().ReadFrom(null!));
    }

    // ------------------------------------------------------------ рассинхрон каталога с раскладкой

    [Fact]
    public void ReadFrom_KindDoesNotMatchWireType_Throws()
    {
        // offset 0 на проводе — f32 (F1), а поле в каталоге ошибочно объявлено как U8:
        // должно упасть явно, а не молча прочитать половину float как байт.
        var field = new ConfigField(Id: 0x12, Name: "Ошибка каталога", Unit: "", ConfigOffset: 0, Kind: ConfigFieldKind.U8);
        var cfg = HwscConfig.Parse(BuildConfig(f1: 72.5f));

        Assert.Throws<ArgumentException>(() => field.ReadFrom(cfg));
    }

    // ------------------------------------------------------------ строковые поля — явный отказ, не тихий проход

    [Fact]
    public void ReadFrom_StrKind_Throws()
    {
        var cfg = HwscConfig.Parse(BuildConfig());

        Assert.Throws<NotSupportedException>(() => StrField().ReadFrom(cfg));
    }

    [Fact]
    public void SerializeValue_StrKind_Throws()
    {
        Assert.Throws<NotSupportedException>(() => StrField().SerializeValue(1.0f));
    }

    // ------------------------------------------------------------ SerializeValue: длина тела по виду

    [Fact]
    public void SerializeValue_F32_Is4Bytes()
    {
        var body = F32Field().SerializeValue(72.5f);

        Assert.Equal(4, body.Length);
        Assert.Equal(72.5f, FrameCodec.ReadF32LE(body, 0));
    }

    [Fact]
    public void SerializeValue_U8_Is1Byte()
    {
        var body = U8Field().SerializeValue(42f);

        Assert.Equal(new byte[] { 42 }, body);
    }

    [Fact]
    public void SerializeValue_U16_Is2Bytes()
    {
        var body = U16Field().SerializeValue(2000f);

        Assert.Equal(2, body.Length);
        Assert.Equal((ushort)2000, FrameCodec.ReadU16LE(body, 0));
    }

    [Theory]
    [InlineData(-1f)]     // за нижней границей u8
    [InlineData(256f)]    // за верхней границей u8
    [InlineData(1.5f)]    // не целое — у u8 нет дробной части
    public void SerializeValue_U8_OutOfRangeOrFractional_Throws(float value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => U8Field().SerializeValue(value));
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(65536f)]
    [InlineData(0.1f)]
    public void SerializeValue_U16_OutOfRangeOrFractional_Throws(float value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => U16Field().SerializeValue(value));
    }
}
