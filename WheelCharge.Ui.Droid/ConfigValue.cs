using WheelCharge.Protocol;

namespace WheelCharge.Ui.Droid;

/// <summary>Чтение поля CONFIG «мягко»: нет данных или каталог разошёлся с раскладкой — прочерк, а
/// не упавший экран. Одно место на всё приложение — раньше эта пара строк лежала копией в каждом
/// экране и в сессии, и каждая копия ловила свой набор исключений.</summary>
public static class ConfigValue
{
    /// <summary><see langword="null"/>, если CONFIG ещё не прочитан либо поле в нём не нашлось.</summary>
    public static float? TryRead(ConfigField field, HwscConfig? config)
    {
        if (config is null) return null;
        try { return field.ReadFrom(config); }
        catch (ArgumentException) { return null; }   // рассинхрон каталога/раскладки — не роняем экран
    }

    /// <summary>Строковое поле CONFIG (имя BLE, язык экрана) — по смещению, как и числовые.</summary>
    public static string ReadString(ConfigField field, HwscConfig config)
    {
        foreach (var f in config.ToFields())
            if (f.Offset == field.ConfigOffset) return f.Value?.ToString() ?? "";
        return "";
    }
}
