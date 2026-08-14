using Android.Content;
using Android.Content.Res;
using Android.Graphics;

namespace WheelCharge.Ui.Droid.Widgets;

/// <summary>
/// Капкан, о котором предупредил владелец 13.08.2026 (тот же, что уже был разобран и исправлен в
/// <c>WheelTalk.Droid/Resources/values/styles.xml</c>): цвет фона знает о системном тёмном режиме
/// сам — тема (<c>AppTheme</c>, пара <c>values</c>/<c>values-night</c>) назначает его через
/// системные атрибуты. А вот цвета, которые код проставляет руками поверх темы (<c>SetTextColor</c>
/// без своего фона под текстом), темы не слушаются вовсе — они те же что на светлом, что на
/// тёмном. Тёмно-зелёный «принято» или тёмная киноварь предупреждения, подобранные на белом фоне,
/// на чёрном оказываются тёмным по тёмному — то же самое, что уже было измерено на снимке в
/// WheelTalk (31 при фоне 31).
/// <para>
/// Лечится не одним «средним» цветом на оба случая (середина плохо читается что на белом, что на
/// чёрном), а явной проверкой текущего режима — здесь, а не надеждой, что где-то рядом её уже
/// сделали.
/// </para>
/// </summary>
public static class ThemeColors
{
    /// <summary>
    /// Экран зарядника тёмный <b>всегда</b>, независимо от режима системы (решение 14.08.2026,
    /// <c>Resources/values/styles.xml</c>): карточки нарисованы тёмным стеклом при любой теме, и
    /// цвета текста обязаны считать фоном именно их, а не режим телефона. Пока здесь стоял
    /// системный режим, светлая тема давала тёмный текст на тёмной карточке — числа пропадали
    /// целиком; поймано на стенде, снимком.
    /// <para>
    /// Метод оставлен вместо того, чтобы разносить <c>true</c> по два десятка мест: появится
    /// когда-нибудь настоящая светлая тема — красить обратно в одном месте, а не искать по коду.
    /// </para>
    /// </summary>
    public static bool IsDark(Context ctx) => true;

    /// <summary>«Принято» — приглушённый зелёный текст без своего фона (WriteFeedback.Show).</summary>
    public static Color Good(Context ctx) => IsDark(ctx) ? Color.Rgb(0x81, 0xC7, 0x84) : Color.Rgb(0x1B, 0x7A, 0x1B);

    /// <summary>Связь установлена — цвет заголовка полосы связи (шапки главного экрана, показаний, «ещё уставок»).</summary>
    public static Color ConnectedGood(Context ctx) => IsDark(ctx) ? Color.Rgb(0x81, 0xC7, 0x84) : Color.Rgb(0x1B, 0x7A, 0x1B);

    /// <summary>Связь потеряна / нейтральный статус — приглушённый, но не тёмный-по-тёмному.</summary>
    public static Color Muted(Context ctx) => IsDark(ctx) ? Color.Rgb(0xAA, 0xAA, 0xAA) : Color.Rgb(0x88, 0x88, 0x88);

    /// <summary>Несвежее измерение (§4 — связь потеряна, число осталось, но потускнело).</summary>
    public static Color Stale(Context ctx) => IsDark(ctx) ? Color.Rgb(0x88, 0x88, 0x88) : Color.Rgb(0x99, 0x99, 0x99);

    /// <summary>«Пишу…» — ожидание, не итог (WriteFeedback.ShowPending). Чуть темнее <see cref="Muted"/>
    /// на светлой теме — так было в исходных цветах стенда, разница мелкая, но сохранена.</summary>
    public static Color Neutral(Context ctx) => IsDark(ctx) ? Color.Rgb(0xBB, 0xBB, 0xBB) : Color.Rgb(0x66, 0x66, 0x66);

    /// <summary>Живое измерение — обычный текст темы, не жёстко чёрный: раньше здесь стоял
    /// #111111, на тёмном фоне неотличимый от самого фона (капкан из описания класса, буквально
    /// тот же случай). Достаточно светлый на любом фоне — берём не «средний», а сам фон-неон
    /// светлого текста темы (Wong-палитра), он один и тот же на обеих иконках/темах.</summary>
    public static Color Live(Context ctx) => IsDark(ctx) ? Color.Rgb(0xF2, 0xF2, 0xF2) : Color.Rgb(0x11, 0x11, 0x11);

    /// <summary>Предупреждение — «отвергнуто прибором», «нет ответа», кривая мощности графика
    /// (TZ-main-screen.md §2). Приглушённая киноварь на светлой, Wong-палитра на тёмной — тот же
    /// приём, что у остальных ролей без своего фона.</summary>
    public static Color Warn(Context ctx) => IsDark(ctx) ? Color.Rgb(0xE6, 0x9F, 0x00) : Color.Rgb(0xB0, 0x40, 0x00);

    /// <summary>Кривая тока графика зарядки (TZ-main-screen.md §2/§7) — тот же синий, что подпись
    /// текущей уставки в кнопках §9.</summary>
    public static Color ChartCurrent(Context ctx) => IsDark(ctx) ? Color.Rgb(0x56, 0xB4, 0xE9) : Color.Rgb(0x00, 0x72, 0xB2);

    /// <summary>Фон полосы сообщений (план 1.1 §2.1) — отказ прибора: заливка, не приглушённый
    /// текст, поэтому свой набор ролей, а не переиспользование <see cref="Warn"/>. Самая заметная
    /// из трёх и единственная не гаснущая по таймеру — уходит только по нажатию на полосу.</summary>
    public static Color MessageError(Context ctx) => IsDark(ctx) ? Color.Rgb(0xC6, 0x28, 0x28) : Color.Rgb(0xB0, 0x20, 0x20);

    /// <summary>Фон полосы сообщений — успешная запись (план 1.1 §2.1).</summary>
    public static Color MessageSuccess(Context ctx) => IsDark(ctx) ? Color.Rgb(0x2E, 0x7D, 0x32) : Color.Rgb(0x1B, 0x5E, 0x20);

    /// <summary>Фон полосы сообщений — нейтральные сведения: «записываю…», отменённое удержание
    /// кнопки питания (план 1.1 §2.1).</summary>
    public static Color MessageInfo(Context ctx) => IsDark(ctx) ? Color.Rgb(0x42, 0x42, 0x42) : Color.Rgb(0x5A, 0x5A, 0x5A);
}
