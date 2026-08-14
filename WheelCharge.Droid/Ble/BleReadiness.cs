using Android;
using Android.App;
using Android.Bluetooth;
using Android.Content;
using Android.Content.PM;
using Android.Locations;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Application = Android.App.Application;

namespace WheelCharge.Droid.Ble;

/// <summary>
/// Всё, что Android хочет видеть готовым, прежде чем Bluetooth заработает — разрешения плюс
/// адаптер плюс (на Android ≤11) переключатель геолокации. Спрашивается по нажатию «Поиск»
/// (APP-TEST.md §«Разрешения»), а не при старте — свежая проверка на каждый заход, а не
/// один раз и вера в память. Приём и повод — те же, что в
/// <c>WheelTalk.Droid/Ble/BleReadiness.cs</c>, урезано под стенд: тут нет погони за колесом
/// в фоне, значит нет ни FOREGROUND_SERVICE, ни POST_NOTIFICATIONS.
/// </summary>
public static class BleReadiness
{
    private const int RequestCode = 4200;

    private static TaskCompletionSource<Permission[]>? _pending;

    /// <summary>Спрашивает недостающие разрешения (если есть, кому спросить) и возвращает
    /// причину, по которой скан невозможен — либо null, если можно начинать.</summary>
    public static async Task<string?> FindProblemAsync(Activity activity)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            await RequestAsync(activity, Manifest.Permission.BluetoothScan!, Manifest.Permission.BluetoothConnect!);
        }
        else
        {
            // На Android ≤11 скан BLE трактуется как способ определить местоположение — без
            // разрешения и без включённой геолокации startScan «успешно стартует» и молчит.
            await RequestAsync(activity, Manifest.Permission.AccessFineLocation!);
        }

        return FindProblem();
    }

    /// <summary>Сама проверка, без запроса разрешений — вынесена отдельно от
    /// <see cref="FindProblemAsync"/> только ради читаемости, второго вызывающего у неё нет:
    /// в этом приложении, в отличие от WheelTalk, нет фоновой погони за колесом, а значит и мест,
    /// куда просился бы отдельный публичный синхронный вариант.</summary>
    private static string? FindProblem()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            if (!IsGranted(Manifest.Permission.BluetoothScan!, Manifest.Permission.BluetoothConnect!))
                return "нет разрешения Bluetooth (Scan/Connect)";

            return IsBluetoothOn() ? null : "Bluetooth выключен";
        }

        if (!IsGranted(Manifest.Permission.AccessFineLocation!))
            return "нет разрешения на геолокацию (нужно для скана BLE на Android ≤11)";

        if (!IsBluetoothOn())
            return "Bluetooth выключен";

        return IsLocationEnabled() ? null : "служба геолокации выключена (нужна для скана BLE на Android ≤11)";
    }

    private static bool IsGranted(params string[] permissions) =>
        Array.TrueForAll(permissions, p => ContextCompat.CheckSelfPermission(Application.Context, p) == Permission.Granted);

    private static Task<Permission[]> RequestAsync(Activity activity, params string[] permissions)
    {
        if (Array.TrueForAll(permissions, p => ContextCompat.CheckSelfPermission(activity, p) == Permission.Granted))
            return Task.FromResult(Array.ConvertAll(permissions, _ => Permission.Granted));

        _pending = new TaskCompletionSource<Permission[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        ActivityCompat.RequestPermissions(activity, permissions, RequestCode);
        return _pending.Task;
    }

    /// <summary>Зовётся из Activity.OnRequestPermissionsResult — это единственный способ узнать ответ.</summary>
    public static void OnRequestPermissionsResult(int requestCode, Permission[] grantResults)
    {
        if (requestCode != RequestCode) return;
        _pending?.TrySetResult(grantResults);
    }

    private static bool IsLocationEnabled()
    {
        var manager = (LocationManager?)Application.Context.GetSystemService(Context.LocationService);
        return manager?.IsLocationEnabled ?? false;
    }

    private static bool IsBluetoothOn()
    {
        var manager = (BluetoothManager?)Application.Context.GetSystemService(Context.BluetoothService);
        return manager?.Adapter?.IsEnabled ?? false;
    }
}
