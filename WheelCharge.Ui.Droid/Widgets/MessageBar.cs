using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace WheelCharge.Ui.Droid.Widgets;

/// <summary>Род сообщения на полосе (план 1.1 §2.1) — определяет и цвет фона, и то, гаснет ли
/// строка сама. Порядок объявления — он же приоритет: значение с меньшим номером важнее и не
/// уступает место менее важному, пока живо.</summary>
public enum MessageSeverity { Error, Success, Info }

/// <summary>
/// Полоса сообщений прибора — накладка поверх содержимого экрана, а не элемент разметки (план 1.1
/// §2.1). Урок WheelTalk назван предостережением, не образцом: пока полоса там жила в разметке, её
/// появление сжимало экран под собой — та же беда раньше жила здесь в нижнем варианте, вылеченная
/// тем, что строка всегда занимала место. Накладка эту цену не платит вовсе.
/// <para>
/// Приоритет вместо очереди: пришедшее сообщение заменяет показанное, только если оно не менее
/// важно. Открытая ошибка не уступает место успеху или сведению — её можно закрыть только тапом по
/// самой полосе; сведения и успех гаснут сами через <see cref="WriteFeedback.SoftLifetime"/> — тот
/// же срок, которым красится и кнопка «Записать» (<see cref="WriteFeedback.FlashButton"/>), одна
/// механика на обе задачи.
/// </para>
/// </summary>
public sealed class MessageBar : FrameLayout
{
    private readonly TextView _text;
    private MessageSeverity? _shown;
    private object? _fadeToken;

    public MessageBar(Context ctx) : base(ctx)
    {
        _text = new TextView(ctx);
        _text.SetTextColor(Color.White);
        _text.SetTypeface(_text.Typeface, TypefaceStyle.Bold);
        _text.Gravity = GravityFlags.Center;
        int padH = (int)ViewFactory.Dp(ctx, 16), padV = (int)ViewFactory.Dp(ctx, 10);
        _text.SetPadding(padH, padV, padH, padV);
        AddView(_text);

        Visibility = ViewStates.Gone;
        // Ошибка уходит только по нажатию на полосу (владелец 14.08.2026) — сама полоса и есть
        // кнопка закрытия, отдельного крестика не заводим.
        Click += (_, _) => { if (_shown == MessageSeverity.Error) Hide(); };
    }

    /// <summary>Отступ от верха экрана до самой полосы — margin, не padding (урок WheelTalk:
    /// паддинг красится фоном полосы и раздувает её на весь инсет). Хозяин (<c>MainScreen</c>)
    /// меряет геометрию шапки связи на экране и сообщает результат сюда — сама полоса о шапке не
    /// знает.</summary>
    public int TopOffset
    {
        set
        {
            if (LayoutParameters is not MarginLayoutParams margin || margin.TopMargin == value) return;
            margin.TopMargin = value;
            LayoutParameters = margin;
        }
    }

    public void Show(string text, MessageSeverity severity)
    {
        if (Visibility == ViewStates.Visible && _shown is { } current && severity > current) return;

        _shown = severity;
        _text.Text = text;
        SetBackgroundColor(BackgroundFor(severity, Context!));
        Visibility = ViewStates.Visible;

        _fadeToken = null;
        if (severity == MessageSeverity.Error) return; // только по нажатию

        object token = new();
        _fadeToken = token;
        PostDelayed(() => { if (ReferenceEquals(_fadeToken, token)) Hide(); }, (long)WriteFeedback.SoftLifetime.TotalMilliseconds);
    }

    public void Hide()
    {
        _fadeToken = null;
        _shown = null;
        Visibility = ViewStates.Gone;
    }

    private static Color BackgroundFor(MessageSeverity severity, Context ctx) => severity switch
    {
        MessageSeverity.Error => ThemeColors.MessageError(ctx),
        MessageSeverity.Success => ThemeColors.MessageSuccess(ctx),
        _ => ThemeColors.MessageInfo(ctx),
    };
}
