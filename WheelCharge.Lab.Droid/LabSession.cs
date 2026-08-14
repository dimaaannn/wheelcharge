using WheelCharge.Lab.Droid.Simulation;
using WheelCharge.Ui.Droid;

namespace WheelCharge.Lab.Droid;

/// <summary>
/// Стендовый двойник <c>AppSession</c>: та же <see cref="ChargerSession"/> с тем же циклом опроса,
/// только прибор под ней выдуман, а «связь» — переключатель. Ни BLE, ни пароля, ни разрешений.
/// </summary>
/// <remarks>
/// Опрос чаще боевого (<see cref="PollInterval"/>): секунда в бою — цена разговора с прибором и
/// то, что держит линк живым; выдумке ждать нечего, а график, который набирается 48 секунд, никто
/// не станет разглядывать. Цикл при этом тот же самый, не второй рядом.
/// </remarks>
public sealed class LabSession : IDisposable
{
    /// <summary>Четверть секунды — окно мини-графика (48 точек) набирается за дюжину секунд.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Адрес и имя выдуманного прибора — публичные: их же показывает экран поиска
    /// стенда, и жить им положено в одном месте, а не в двух похожих строках.</summary>
    public const string DeviceAddress = "A4:C1:38:1A:B0:01";
    public const string DeviceName = "GULI-LAB";

    public SimulatedCharger Charger { get; } = new();
    public ChargerSession Live { get; }

    public LabSession()
    {
        Live = new ChargerSession(pollInterval: PollInterval);
        Connect();
    }

    public bool IsConnected => Live.IsConnected;

    /// <summary>«Прибор на связи» — тот же <see cref="ChargerSession.Attach"/>, каким боевая
    /// сессия отдаёт живой GULI после входа по паролю.</summary>
    public void Connect()
    {
        if (Live.IsConnected) return;
        Live.Log.Action("стенд: связь установлена (выдумка)");
        Live.Attach(Charger, DeviceAddress, DeviceName);
    }

    /// <summary>«Связь оборвалась» — то, ради чего стенд и заведён: видно, как гаснут кнопки,
    /// отменяется удержание питания и тускнеют цифры, не дожидаясь, пока прибор уйдёт из эфира сам.</summary>
    public void Drop()
    {
        if (!Live.IsConnected) return;
        Live.Log.Action("стенд: связь оборвана (выдумка)");
        Live.Detach();
    }

    public void Dispose() => Live.Dispose();
}
