using System.Text.Json;
using Android.Content;

namespace WheelCharge.Ui.Droid.Presets;

/// <summary>
/// Наборы — на телефоне, тем же приёмом, что пароль (<c>PasswordStore</c>): <c>SharedPreferences</c>,
/// один ключ, JSON целиком. Владелец задаёт наборы сам — никакого «зашитого списка» в коде
/// (docs/APP-DESIGN.md §2.4).
/// </summary>
public static class PresetStore
{
    private const string PrefsName = "hwsc_prefs";
    private const string Key = "presets_json";

    public static List<Preset> Load(Context ctx)
    {
        string? json = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.GetString(Key, null);
        if (string.IsNullOrEmpty(json)) return [];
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
}
