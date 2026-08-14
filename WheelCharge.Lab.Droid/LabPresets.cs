using Android.Content;
using WheelCharge.Ui.Droid.Presets;

namespace WheelCharge.Lab.Droid;

/// <summary>
/// Три набора при первом запуске стенда — иначе лента наборов пуста, а её-то и надо смотреть:
/// галочку совпадения с прибором, сводку применения, кнопку правки. Дальше наборы живут по общим
/// правилам (<see cref="PresetStore"/>, свои <c>SharedPreferences</c> стендового пакета) — правь,
/// удаляй, заводи новые: боевого приложения это не касается, у него своё хранилище.
/// </summary>
internal static class LabPresets
{
    public static void SeedIfEmpty(Context ctx)
    {
        if (PresetStore.Load(ctx).Count > 0) return;

        PresetStore.Save(ctx,
        [
            // Первый — ровно под уставки выдуманного прибора: на нём видна галочка «совпадает».
            Make("Sherman", 100.8f, 5f),
            Make("Ночью", 100.8f, 1.5f),
            Make("Master", 134.4f, 5f),
        ]);
    }

    private static Preset Make(string name, float volts, float amps) =>
        new(PresetStore.NewId(), name, [new(ConfigIds.OutputVoltage, volts), new(ConfigIds.OutputCurrent, amps)]);
}
