using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace WheelCharge.Ui.Droid.Widgets;

/// <summary>Мелкие строительные блоки экрана — общий стиль карточек/паддингов, чтобы не повторять
/// один и тот же набор настроек TextView/фонов в каждом месте главного экрана (TZ-main-screen.md §1).</summary>
public static class ViewFactory
{
    public static float Dp(Context ctx, float dp) => dp * ctx.Resources!.DisplayMetrics!.Density;

    /// <summary>Тёмное стекло карточек и ярлыков наборов (TZ §1) — один цвет на оба, вынесен сюда,
    /// чтобы код, временно красящий ярлык (пометка «похоже, не примет», MainScreen), знал, во что
    /// вернуть фон обратно, не держа копию литерала у себя.</summary>
    public static readonly Color CardBackground = Color.Rgb(0x14, 0x15, 0x17);

    /// <summary>Карточка экрана (TZ §1: фон <c>#141517</c>, обводка <c>rgba(255,255,255,.08)</c>) —
    /// один фон на все карточки, светлая тема не задана макетом (§12) и здесь не различается: сами
    /// карточки — нейтральное тёмное стекло поверх любой темы, текст внутри красится через
    /// <see cref="ThemeColors"/> как обычно.</summary>
    public static LinearLayout Card(Context ctx, float radiusDp = 16f)
    {
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var bg = new GradientDrawable();
        bg.SetColor(CardBackground);
        bg.SetCornerRadius(Dp(ctx, radiusDp));
        bg.SetStroke((int)Dp(ctx, 1), Color.Argb(20, 255, 255, 255));
        card.Background = bg;
        int pad = (int)Dp(ctx, 12);
        card.SetPadding(pad, pad, pad, pad);
        var lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, LinearLayout.LayoutParams.WrapContent);
        lp.SetMargins(0, (int)Dp(ctx, 6), 0, (int)Dp(ctx, 6));
        card.LayoutParameters = lp;
        return card;
    }

    public static TextView SectionHeader(Context ctx, string text)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = 18 };
        tv.SetTypeface(tv.Typeface, TypefaceStyle.Bold);
        tv.SetPadding(0, 32, 0, 8);
        return tv;
    }

    public static TextView Label(Context ctx, string text, float size = 14)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = size };
        tv.SetPadding(0, 4, 0, 4);
        return tv;
    }

    /// <summary>Строка «имя = значение единица» — обычная уставка/значение.</summary>
    public static TextView Row(Context ctx, string text) => Label(ctx, text);

    public static Button ActionButton(Context ctx, string text) => ChipButton(ctx, text);

    /// <summary>Прозрачность недоступной кнопки (план 1.1 §1.5) — тот же приём, что уже гасит
    /// свежесть чисел на главном экране (<c>_powerStateWord.Alpha</c> в <c>MainScreen</c>), а не
    /// перекраска фона: у ярлыков наборов фон и так красит извне <c>MainScreen.ApplyLimitTint</c>
    /// (галочка совпадения / «похоже, не примет»), и второй хозяин той же заливки гонялся бы с ним
    /// по каждому тику опроса, стирая то один, то другой результат.</summary>
    public const float DisabledAlpha = 0.35f;

    /// <summary>
    /// Кнопка в стиле карточек экрана (владелец 13.08.2026: «кнопки выбираются из стиля»). Готовая
    /// <c>Button</c> платформы приносила с собой чужой вид — светло-серую плашку с тенью, ПРОПИСНЫМИ
    /// буквами и своими полями, — и рядом с тёмными карточками читалась как деталь другого
    /// приложения. Здесь тот же фон, тот же радиус и та же обводка, что у <see cref="Card"/>.
    /// <para>
    /// Прописные буквы сняты не ради красоты: имя набора человек пишет сам («Sherman», «Ночью»), и
    /// платформа переписывала его капсом — набор переставал выглядеть тем, что ввели.
    /// </para>
    /// </summary>
    public static Button ChipButton(Context ctx, string text, float radiusDp = 12f)
    {
        var b = new EnabledAwareButton(ctx) { Text = text };
        b.SetAllCaps(false);
        var bg = new GradientDrawable();
        bg.SetColor(Color.Rgb(0x14, 0x15, 0x17));
        bg.SetCornerRadius(Dp(ctx, radiusDp));
        bg.SetStroke((int)Dp(ctx, 1), Color.Argb(20, 255, 255, 255));
        b.Background = bg;
        b.SetTextColor(ThemeColors.Live(ctx));
        b.StateListAnimator = null;   // подъём и тень платформенной кнопки — чужой язык на плоских карточках
        int padH = (int)Dp(ctx, 12), padV = (int)Dp(ctx, 8);
        b.SetPadding(padH, padV, padH, padV);
        b.SetMinimumHeight((int)Dp(ctx, 44));   // палец, а не глаз: меньше 44dp промахиваются
        return b;
    }

    /// <summary>Гаснет вместе с <c>Enabled</c> (план 1.1 §1.5) — платформенная <c>Button</c> сама
    /// вид недоступности не меняет, и мёртвая кнопка выглядела нажимаемой вопреки обещанию README
    /// «кнопки гаснут, чтобы нажатие не ушло в никуда». Разово здесь, а не в каждом экране, который
    /// ставит <c>Enabled = false</c> — правит разом все кнопки обоих экранов, включая будущие.</summary>
    private sealed class EnabledAwareButton : Button
    {
        public EnabledAwareButton(Context ctx) : base(ctx) { }

        public override bool Enabled
        {
            get => base.Enabled;
            set
            {
                base.Enabled = value;
                Alpha = value ? 1f : DisabledAlpha;
            }
        }
    }

    /// <summary>Контейнер экрана верхнего уровня — свои поля от края (владелец 13.08.2026,
    /// замечание 2: доли/dp, не «жёсткие» числа под один телефон). Раньше здесь стояли сырые
    /// пиксели (24/8) — не dp: на разной плотности экрана они выглядели то тоньше, то толще
    /// полей у карточек (<see cref="Card"/>, те считают через <see cref="Dp"/>), отсюда и
    /// «неровные» отступы от края на одних телефонах при том, что на BV6600 казалось нормальным.
    /// <para>
    /// ⚠ <b>Поля кладутся ОДИН раз — на самый верхний контейнер экрана.</b> Вложенная колонка
    /// внутри такой же колонки складывала свои поля с родительскими: 12 + 12 = 24 dp с каждого
    /// края, и плитки становились уже, чем должны, при пустых полосах по бокам (замечание
    /// владельца 13.08.2026 — «таблички слишком узкие, по бокам полно места»). Для внутренних
    /// колонок есть <see cref="Column"/> — без полей вовсе.
    /// </para></summary>
    public static LinearLayout VerticalLayout(Context ctx)
    {
        var layout = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        int padH = (int)Dp(ctx, 12), padV = (int)Dp(ctx, 8);
        layout.SetPadding(padH, padV, padH, padV);
        return layout;
    }

    /// <summary>Внутренняя колонка — без собственных полей: их уже поставил внешний
    /// <see cref="VerticalLayout"/>, а второй раз они складываются (см. предупреждение там же).</summary>
    public static LinearLayout Column(Context ctx) => new(ctx) { Orientation = Orientation.Vertical };

    public static LinearLayout HorizontalLayout(Context ctx) => new(ctx) { Orientation = Orientation.Horizontal };

    /// <summary>Ряд карточек/кнопок одинаковой ширины с равным зазором между ними (плитки
    /// телеметрии §5, кнопки уставок §9) — доля экрана (вес 1 на ячейку), не расчёт по dp под
    /// конкретную ширину экрана: так строка остаётся ровной на 320/360/393/~600dp без переделки.
    /// Зазор — только МЕЖДУ ячейками (первая/последняя не получают лишний отступ поверх паддинга
    /// панели, иначе крайняя плитка съезжала бы глубже, чем карточка над ней). Ширина/вес каждой
    /// ячейки проставляются здесь поверх уже заданных <see cref="Card"/> отступов — те (верх/низ)
    /// сохраняются, а не пересоздаются заново.</summary>
    public static LinearLayout EqualRow(Context ctx, float gapDp, params View[] cells)
    {
        var row = HorizontalLayout(ctx);
        int gap = (int)Dp(ctx, gapDp);
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            var lp = cell.LayoutParameters as LinearLayout.LayoutParams
                ?? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            lp.Width = 0;
            lp.Weight = 1f;
            if (i > 0) lp.LeftMargin = gap;
            cell.LayoutParameters = lp;
            row.AddView(cell);
        }
        return row;
    }

    /// <summary>Крупная живая величина (текущее напряжение/ток/состояние выхода) — заметно
    /// крупнее обычной строки, чтобы «уставка» и «текущее» не путались с одного взгляда.</summary>
    public static TextView BigStat(Context ctx, string text)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = 20 };
        tv.SetTypeface(tv.Typeface, TypefaceStyle.Bold);
        tv.SetPadding(0, 8, 0, 8);
        return tv;
    }

    public static View Divider(Context ctx)
    {
        var v = new View(ctx) { LayoutParameters = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, 2) };
        v.SetBackgroundColor(Color.Rgb(0xCC, 0xCC, 0xCC));
        return v;
    }
}
