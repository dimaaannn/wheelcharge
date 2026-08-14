using Android.Content;

namespace WheelCharge.Droid;

/// <summary>
/// Пароль и адрес прибора — <c>SharedPreferences</c>, тем же приёмом, каким пароль хранит родное
/// приложение зарядника (оно тоже держит его там же, не в файле и не в базе). Простое хранилище,
/// не сейф — шифрования нет и не выдумывается. В лог из этого класса пароль не попадает; в самом
/// протокольном логе он виден намеренно — владелец решил писать все запросы и ответы без
/// изъятий, редактирования байт check_pass больше нет (см. <c>UiHwscLog</c>).
/// </summary>
/// <remarks>
/// <see cref="SaveStoppedByUser"/>/<see cref="LoadStoppedByUser"/> — приём один в один с
/// <c>WheelTalk.Droid/Configuration/
/// WheelOptions.cs</c> (<c>StoppedByRider</c>) и <c>UserSettingsStore.SaveWheel</c>/
/// <c>SaveStoppedByRider</c>: адрес и пароль при ручном отключении НЕ стираются (к ним привязан
/// весь смысл повторного входа), стирается только желание подключаться заново — отдельным флагом.
/// Флаг снимается ровно одним способом — успешным выбором/входом на экране подключения
/// (<see cref="SaveDevice"/>), и ставится ровно одним — кнопкой «Отключиться» (жестом человека, не
/// событием BLE — обрыв связи сам по себе флаг не трогает). Читает флаг одно место —
/// <c>WheelCharge.App.Charging.ReconnectPolicy</c> в <c>MainActivity</c>: пока флаг снят и прибор
/// известен, обрыв связи гонит приложение обратно к нему само (план 1.1 §1.3, владелец 14.08.2026).
/// </remarks>
internal static class PasswordStore
{
    private const string PrefsName = "hwsc_prefs";
    private const string PasswordKey = "device_password";
    private const string AddressKey = "device_address";
    private const string StoppedByUserKey = "stopped_by_user";

    public static string? Load(Context ctx) =>
        ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.GetString(PasswordKey, null);

    public static void Save(Context ctx, string password) =>
        ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.Edit()?.PutString(PasswordKey, password)?.Apply();

    /// <summary>Прибор, к которому подключаться самому при старте приложения — пусто до первого
    /// успешного входа, тот же смысл, что пустой <c>WheelOptions.Address</c> у WheelTalk.</summary>
    public static string? LoadAddress(Context ctx) =>
        ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.GetString(AddressKey, null);

    /// <summary>Запомнить прибор и снять «отключено пользователем» — тот же жест, что
    /// <c>UserSettingsStore.SaveWheel</c>: выбор/вход на экране подключения и есть единственное,
    /// что отменяет предыдущее «оставь этот прибор».</summary>
    public static void SaveDevice(Context ctx, string address)
    {
        var editor = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.Edit();
        editor?.PutString(AddressKey, address);
        editor?.PutBoolean(StoppedByUserKey, false);
        editor?.Apply();
    }

    public static bool LoadStoppedByUser(Context ctx) =>
        ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.GetBoolean(StoppedByUserKey, false) ?? false;

    /// <summary>«Отключиться» нажали сами — до следующего выбора/входа на экране подключения
    /// приложение к прибору само не идёт. Адрес и пароль не трогаются.</summary>
    public static void SaveStoppedByUser(Context ctx) =>
        ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.Edit()?.PutBoolean(StoppedByUserKey, true)?.Apply();
}
