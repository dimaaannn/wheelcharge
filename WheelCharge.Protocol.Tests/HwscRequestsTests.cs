using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>
/// Слой запросов (docs/LIB-DESIGN.md): каждый метод держит кадр и ExpectedCmd вместе. Ответ
/// прибора ждём строго эхом кода запроса (docs/PROTOCOL.md §9 «Живой захват») — разведочная
/// терпимость к «второму допустимому коду» снята владельцем 13.08.2026: пока коды были
/// неизвестны, она помогала, а сейчас лишь прятала бы рассинхрон.
/// </summary>
public class HwscRequestsTests
{
    [Fact]
    public void FirmwareVersion_ExpectsEchoOfOwnCode()
    {
        var r = HwscRequests.FirmwareVersion();
        Assert.Equal(Cmd.FwVerReq, r.Frame[1]);
        Assert.Equal(Cmd.FwVerReq, r.ExpectedCmd);
        Assert.Equal("get_fw_ver", r.Name);
    }

    [Fact]
    public void SerialNumber_ExpectsEchoOfOwnCode()
    {
        var r = HwscRequests.SerialNumber();
        Assert.Equal(Cmd.Sn, r.Frame[1]);
        Assert.Equal(Cmd.Sn, r.ExpectedCmd);
    }

    [Fact]
    public void Config_ExpectsEchoOfOwnCode()
    {
        var r = HwscRequests.Config();
        Assert.Equal(Cmd.GetConfig, r.Frame[1]);
        Assert.Equal(Cmd.GetConfig, r.ExpectedCmd);
    }

    [Fact]
    public void Values_ExpectsEchoOfOwnCode()
    {
        var r = HwscRequests.Values();
        Assert.Equal(Cmd.GetValues, r.Frame[1]);
        Assert.Equal(Cmd.GetValues, r.ExpectedCmd);
    }

    [Fact]
    public void CheckPassword_BuildsMd5HexPayload_ExpectsEchoOfOwnCode()
    {
        var r = HwscRequests.CheckPassword("secret");
        Assert.Equal(Cmd.CheckPass, r.Frame[1]);
        Assert.Equal(Cmd.CheckPass, r.ExpectedCmd);
        Assert.Equal((byte)0, r.Frame[^2]);   // завершающий NUL после хеша, перед CHK
        Assert.Equal(33, r.Frame.Length - 3); // тело = 32 символа MD5-hex + NUL
    }

    [Fact]
    public void ChangePassword_ExpectsRespChangePass()
    {
        var r = HwscRequests.ChangePassword("old", "new");
        Assert.Equal(Cmd.ChangePass, r.Frame[1]);
        Assert.Equal(Cmd.RespChangePass, r.ExpectedCmd);
    }

    [Fact]
    public void Write_F32Field_ExpectsEchoOfFieldId_NotDoubledCmd()
    {
        var field = new ConfigField(Id: 0x12, Name: "TestField", Unit: "В", ConfigOffset: 0, Kind: ConfigFieldKind.F32);
        var r = HwscRequests.Write(field, 72.5f);

        Assert.Equal(field.Id, r.Frame[1]);
        Assert.Equal(field.Id, r.ExpectedCmd);   // save_config — эхо того же id, не удвоенный код
        Assert.Equal(72.5f, FrameCodec.ReadF32LE(r.Frame, 2));
        Assert.Equal(4, r.Frame.Length - 3);     // LEN,CMD,...,CHK — тело f32 = 4 байта
    }

    [Fact]
    public void Write_U8Field_BodyIsOneByte_NotFour()
    {
        // Грех, который лечим: поле "температура" — не float32. Прежде Write слал
        // Payload.F32 всегда, и на такое поле уходило 4 байта вместо одного.
        var field = new ConfigField(Id: 0x17, Name: "protect_temp", Unit: "°C", ConfigOffset: 47, Kind: ConfigFieldKind.U8);
        var r = HwscRequests.Write(field, 60f);

        Assert.Equal(1, r.Frame.Length - 3);     // LEN,CMD,BODY[1],CHK
        Assert.Equal((byte)60, r.Frame[2]);
    }

    [Fact]
    public void Write_U16Field_BodyIsTwoBytes()
    {
        var field = new ConfigField(Id: 0x27, Name: "limit_power", Unit: "Вт", ConfigOffset: 87, Kind: ConfigFieldKind.U16);
        var r = HwscRequests.Write(field, 2000f);

        Assert.Equal(2, r.Frame.Length - 3);
        Assert.Equal((ushort)2000, FrameCodec.ReadU16LE(r.Frame, 2));
    }

    [Fact]
    public void Write_StrField_RefusesInstead_OfSilentlySendingFloat()
    {
        var field = new ConfigField(Id: 0x1E, Name: "ble_name", Unit: "", ConfigOffset: 52, Kind: ConfigFieldKind.Str);

        Assert.Throws<System.NotSupportedException>(() => HwscRequests.Write(field, 1.0f));
    }

    [Theory]
    // ⚠ Полярность обратная интуиции (живой захват, владелец сверил с родным приложением):
    // 0 = замкнут = включён, 1 = разомкнут = выключен. SetOutput(true) — это "замкни", то
    // есть байт 0; перепутать здесь значило бы кнопкой "включить" выход разомкнуть.
    [InlineData(true, (byte)0)]
    [InlineData(false, (byte)1)]
    public void SetOutput_BuildsOneByteBody_ExpectsEchoOfOutputOnId(bool on, byte expectedByte)
    {
        var r = HwscRequests.SetOutput(on);

        Assert.Equal(Cmd.OutputOnId, r.Frame[1]);
        Assert.Equal(Cmd.OutputOnId, r.ExpectedCmd);
        Assert.Equal(1, r.Frame.Length - 3);       // тело — u8, один байт, не CONFIG-поле
        Assert.Equal(expectedByte, r.Frame[2]);
    }
}
