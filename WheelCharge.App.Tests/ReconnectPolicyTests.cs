using WheelCharge.App.Charging;
using Xunit;

namespace WheelCharge.App.Tests;

/// <summary>
/// Правило переподключения (владелец 14.08.2026, план 1.1 §1.3) — три входа и три исхода, цена
/// ошибки видна прямо в жалобе: «иногда переподключение не происходит, иногда кидает на страницу
/// поиска».
/// </summary>
public class ReconnectPolicyTests
{
    [Fact]
    public void СвязьОборваласьПриИзвестномПриборе_Гонимся()
    {
        Assert.True(ReconnectPolicy.ShouldChase(hasSavedDevice: true, stoppedByUser: false, isConnected: false));
    }

    [Fact]
    public void УжеПодключены_ГнатьсяНекуда()
    {
        Assert.False(ReconnectPolicy.ShouldChase(hasSavedDevice: true, stoppedByUser: false, isConnected: true));
    }

    [Fact]
    public void ЧеловекСамОтключился_НеПытаемся()
    {
        Assert.False(ReconnectPolicy.ShouldChase(hasSavedDevice: true, stoppedByUser: true, isConnected: false));
    }

    [Fact]
    public void ПриборНеВыбирали_НеПытаемся()
    {
        Assert.False(ReconnectPolicy.ShouldChase(hasSavedDevice: false, stoppedByUser: false, isConnected: false));
    }

    [Fact]
    public void КнопкаПриИзвестномПриборе_КТомуЖе()
    {
        Assert.Equal(ReconnectAction.Reconnect, ReconnectPolicy.ForButton(hasSavedDevice: true, stoppedByUser: false));
    }

    [Fact]
    public void КнопкаПослеОтключенияЧеловеком_ВПоиск()
    {
        Assert.Equal(ReconnectAction.Search, ReconnectPolicy.ForButton(hasSavedDevice: true, stoppedByUser: true));
    }

    [Fact]
    public void КнопкаБезСохранённогоПрибора_ВПоиск()
    {
        Assert.Equal(ReconnectAction.Search, ReconnectPolicy.ForButton(hasSavedDevice: false, stoppedByUser: false));
    }

    [Fact]
    public void КнопкаБезПрибораИСОтметкойУшедшего_ВсёРавноВПоиск()
    {
        Assert.Equal(ReconnectAction.Search, ReconnectPolicy.ForButton(hasSavedDevice: false, stoppedByUser: true));
    }
}
