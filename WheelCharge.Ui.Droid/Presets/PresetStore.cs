using System.Text.Json;
using Android.Content;
using WheelCharge.App.Charging;

namespace WheelCharge.Ui.Droid.Presets;

/// <summary>
/// Наборы — на телефоне, тем же приёмом, что пароль (<c>PasswordStore</c>): <c>SharedPreferences</c>,
/// один ключ, JSON целиком.
/// </summary>
public static class PresetStore
{
    private const string PrefsName = "hwsc_prefs";
    private const string Key = "presets_json";

    /// <summary>
    /// Единственный набор, который приложение заводит само (владелец 14.08.2026), — **образец, а
    /// не рекомендация**: особой роли он не несёт, кроме как показать человеку, что наборы вообще
    /// бывают и как они выглядят. Годится ровно для того колеса, чьё имя носит; чужому прибору
    /// его напряжение может оказаться и не по силам — тогда прибор ответит отказом, и это
    /// нормальный ход дела, а не поломка.
    /// <para>
    /// Числа берутся из каталога колёс, а не пишутся здесь руками: напряжение полного заряда
    /// Sherman L — это <c>36 × 4,2</c>, и жить оно должно в одном месте
    /// (<see cref="WheelTemplates"/>). Ток — 5 А, обычный для этих зарядников; он свойство
    /// прибора и привычки хозяина, а не колеса, и правится долгим тапом по набору.
    /// </para>
    /// </summary>
    private const string DefaultWheel = "Sherman L";
    private const float DefaultCurrentAmps = 5f;

    public static List<Preset> Load(Context ctx)
    {
        var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        string? json = prefs?.GetString(Key, null);

        // Ключа нет вовсе — приложение поставили только что. Заводим один набор и сразу
        // сохраняем: дальше ключ существует, и удалённый человеком набор больше не вернётся.
        // Пустой список (все наборы удалили) — это не первый запуск, и подсовывать своё туда
        // нельзя: удаление должно держаться.
        if (json is null)
        {
            var seeded = new List<Preset> { DefaultPreset() };
            Save(ctx, seeded);
            return seeded;
        }

        if (json.Length == 0) return [];
        try
        {
            return JsonSerializer.Deserialize<List<Preset>>(json) ?? [];
        }
        catch (JsonException)
        {
            // Битый JSON (ручное редактирование бэкапа, смена формата) не должен ронять экран —
            // человек просто увидит пустую ленту и заведёт наборы заново.
            return [];
        }
    }

    public static void Save(Context ctx, List<Preset> presets)
    {
        string json = JsonSerializer.Serialize(presets);
        ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.Edit()?.PutString(Key, json)?.Apply();
    }

    public static string NewId() => Guid.NewGuid().ToString("N");

    private static Preset DefaultPreset()
    {
        var wheel = WheelTemplates.All.First(t => t.Model == DefaultWheel);
        // Имя — одна модель, без марки: ярлык узкий (три в ряду), и «Veteran Sherman L» в нём
        // обрезался многоточием — увидено на стенде.
        return new Preset(NewId(), wheel.Model,
        [
            new PresetSetpoint(ConfigIds.OutputVoltage, wheel.FullVolts),
            new PresetSetpoint(ConfigIds.OutputCurrent, DefaultCurrentAmps),
        ]);
    }
}
