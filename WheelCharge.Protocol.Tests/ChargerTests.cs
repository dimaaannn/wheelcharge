using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using WheelCharge.Protocol;
using Xunit;

namespace WheelCharge.Protocol.Tests;

/// <summary>
/// Разделение API (docs/API-SPLIT.md, владелец 13.08.2026): <see cref="Charger"/> — общий, тринадцать
/// ручек и три чтения; <see cref="ChargerService"/> — служебная дверь, доступна вся уставочная
/// кухня. Замок: общим нельзя записать служебное поле — структурно, а не по недосмотру.
/// </summary>
public class ChargerTests
{
    /// <summary>Транспорт, который отвечает "принято" (0x01) эхом на любой save_config,
    /// и никак иначе не отвечает — этого достаточно для проверки маршрутизации записи.</summary>
    private static (Charger Charger, List<byte[]> Sent) FakeCharger()
    {
        var sent = new List<byte[]>();
        HwscSession? session = null;
        Task Send(byte[] frame, CancellationToken ct)
        {
            sent.Add(frame);
            byte cmd = frame[1];
            session!.Receive(FrameCodec.Build(cmd, new byte[] { Cmd.OkStatus }));   // эхо id, "принято"
            return Task.CompletedTask;
        }
        session = new HwscSession(Send);
        return (new Charger(session), sent);
    }

    // ------------------------------------------------------------ замок: структурная закрытость

    [Fact]
    public void Charger_PublicMethods_NeverExposeConfigFieldParameter()
    {
        var offenders = typeof(Charger).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(ConfigField)))
            .Select(m => m.Name)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Charger_HasNoGenericCatalogAccess_OnlyNamedSetters()
    {
        // Ни ConfigFields, ни IReadOnlyList<ConfigField> нигде в публичной поверхности Charger —
        // ни как параметр, ни как возврат: перечислить служебные поля через Charger нельзя.
        var methods = typeof(Charger).GetMethods(BindingFlags.Public | BindingFlags.Instance);

        Assert.DoesNotContain(methods, m => m.ReturnType == typeof(ConfigField) || m.ReturnType == typeof(IReadOnlyList<ConfigField>));
        Assert.DoesNotContain(methods, m => m.GetParameters().Any(p =>
            p.ParameterType == typeof(IReadOnlyList<ConfigField>) || p.ParameterType == typeof(ConfigField[])));
    }

    [Fact]
    public void Charger_HasExactlyThirteenSetters()
    {
        var setters = typeof(Charger).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name.StartsWith("Set") && m.Name.EndsWith("Async"))
            .Select(m => m.Name)
            .Distinct()
            .ToList();

        Assert.Equal(13, setters.Count);
    }

    [Fact]
    public void ChargerService_SetAsync_AcceptsConfigField_ByDesign()
    {
        // Служебная дверь — единственное место, где ConfigField торчит параметром наружу.
        var hasFloatOverload = typeof(ChargerService).GetMethod(nameof(ChargerService.SetAsync), new[] { typeof(ConfigField), typeof(float), typeof(CancellationToken) });
        var hasStringOverload = typeof(ChargerService).GetMethod(nameof(ChargerService.SetAsync), new[] { typeof(ConfigField), typeof(string), typeof(CancellationToken) });

        Assert.NotNull(hasFloatOverload);
        Assert.NotNull(hasStringOverload);
    }

    // ------------------------------------------------------------ поведение: общий пишет то, что называет

    [Fact]
    public async Task SetVoltageAsync_WritesOutputVoltageId()
    {
        var (charger, sent) = FakeCharger();

        var result = await charger.SetVoltageAsync(72.5f, CancellationToken.None);

        Assert.True(result.Acked);
        Assert.Equal(ConfigFields.OutputVoltage.Id, sent[0][1]);
        Assert.Equal(72.5f, FrameCodec.ReadF32LE(sent[0], 2));
    }

    [Fact]
    public async Task SetButtonControlAsync_WritesButtonControlId()
    {
        var (charger, sent) = FakeCharger();

        await charger.SetButtonControlAsync(true, CancellationToken.None);

        Assert.Equal(ConfigFields.ButtonControl.Id, sent[0][1]);
        Assert.Equal((byte)1, sent[0][2]);
    }

    [Fact]
    public async Task SetBleNameAsync_SendsUtf8Body()
    {
        var (charger, sent) = FakeCharger();

        await charger.SetBleNameAsync("wheel", CancellationToken.None);

        Assert.Equal(ConfigFields.BleName.Id, sent[0][1]);
        var body = sent[0][2..^1];
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes("wheel"), body);
    }

    // ------------------------------------------------------------ поведение: служебная дверь не ограничена

    [Fact]
    public async Task Service_SetAsync_WritesServiceOnlyField()
    {
        var (charger, sent) = FakeCharger();

        var result = await charger.Service.SetAsync(ConfigFields.TempProtect, 70f, CancellationToken.None);

        Assert.True(result.Acked);
        Assert.Equal(ConfigFields.TempProtect.Id, sent[0][1]);
    }

    [Fact]
    public async Task Service_SetAsync_AlsoWritesGeneralField_NotRestricted()
    {
        // "Сервисный и читать, и писать позволяет" — включая поля общего API: запрет не наш уровень.
        var (charger, sent) = FakeCharger();

        var result = await charger.Service.SetAsync(ConfigFields.OutputVoltage, 72.5f, CancellationToken.None);

        Assert.True(result.Acked);
        Assert.Equal(ConfigFields.OutputVoltage.Id, sent[0][1]);
    }

    [Fact]
    public async Task Service_SetAsync_String_WritesDisplayLanguage()
    {
        var (charger, sent) = FakeCharger();

        await charger.Service.SetAsync(ConfigFields.DisplayLanguage, "en", CancellationToken.None);

        Assert.Equal(ConfigFields.DisplayLanguage.Id, sent[0][1]);
        var body = sent[0][2..^1];
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes("en"), body);
    }
}
