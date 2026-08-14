using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Path = Android.Graphics.Path;

namespace WheelCharge.Ui.Droid.Widgets;

/// <summary>
/// Кнопка питания с удержанием (TZ-main-screen.md §5) — заменяет прежний <c>AlertDialog</c>.
/// Самое опасное место экрана: цена ошибки не опечатка, а чужое колесо на проводе. Правила,
/// которые нельзя смягчать (владелец, устно к TZ):
/// <list type="bullet">
/// <item>отпустил раньше срока — команда НЕ уходит, подпись возвращается сама;</item>
/// <item>палец ушёл за пределы кнопки во время удержания — то же самое, что отпустить;</item>
/// <item>обрыв связи во время удержания — <see cref="CancelIfHolding"/> гасит заливку до того,
/// как вызывающий поставит <c>Enabled = false</c>;</item>
/// <item>подпись всегда говорит, что случится по нажатию — состояние берётся только из
/// телеметрии (<see cref="SetPowerOn"/>), никогда не из локального «мы вроде включили».</item>
/// </list>
/// Подача питания — удержание <see cref="HoldMs"/> с видимой заливкой слева направо; отключение —
/// одно нажатие (обесточить сейчас безопаснее, чем не успеть, TZ §5). Заливку и фон рисует
/// собственный <see cref="Surface"/> (<c>Canvas</c>, без сторонних библиотек — тот же приём, что у
/// <see cref="ChargeChartView"/>), подпись — обычный <see cref="TextView"/> поверх него.
/// </summary>
public sealed class PowerHoldButton : FrameLayout
{
    public const int HoldMs = 1000;

    private static readonly Color OffBackground = Color.Rgb(0x7A, 0x3A, 0x0E);   // приглушённая киноварь
    private static readonly Color OnBackground = Color.Rgb(0x3A, 0x3D, 0x42);    // нейтральный
    private static readonly Color UnknownBackground = Color.Rgb(0x3A, 0x3D, 0x42);

    /// <summary>Заливка дошла до конца — команда ушла, палец можно снимать. Зелёный держится,
    /// пока палец на кнопке, и уходит с отпусканием (владелец 14.08.2026): это подтверждение
    /// жеста, а не состояние прибора — состояние скажет карточка «ПИТАНИЕ».</summary>
    private static readonly Color DoneBackground = Color.Rgb(0x2E, 0x7D, 0x32);

    /// <summary>Удержание дошло до конца — вызывающий обязан отправить <c>SetOutputAsync(true, ct)</c>.</summary>
    public event Action? HoldCompleted;

    /// <summary>Одиночный тап, когда питание уже включено — вызывающий отправляет
    /// <c>SetOutputAsync(false, ct)</c>.</summary>
    public event Action? TapTriggered;

    /// <summary>Удержание прервано (отпустили раньше срока, палец ушёл за пределы, обрыв связи) —
    /// команда не отправлялась, экран обязан сказать об этом словами (TZ §6:
    /// «отменено — питание не менялось»).</summary>
    public event Action? HoldCancelled;

    private readonly Surface _surface;
    private readonly TextView _label;
    private ValueAnimator? _animator;
    private bool _holding;
    private bool _downInside;

    /// <summary>
    /// Удержание этого касания уже отправило команду. Палец при этом ещё на кнопке, и его
    /// отпускание не должно считаться новым нажатием: пока держали, прибор успел включиться, и
    /// прежний код читал отпускание как тап по ВКЛЮЧЁННОМУ прибору — то есть выключал его
    /// обратно (найдено владельцем 14.08.2026). Признак живёт до конца жеста и сбрасывается
    /// следующим касанием.
    /// </summary>
    private bool _actionSent;
    private bool? _powerOn;

    public PowerHoldButton(Context ctx) : base(ctx)
    {
        Clickable = true;
        Focusable = true;

        _surface = new Surface(ctx) { LayoutParameters = new LayoutParams(LayoutParams.MatchParent, LayoutParams.MatchParent) };
        AddView(_surface);

        _label = new TextView(ctx)
        {
            Gravity = GravityFlags.Center,
            TextSize = 16,
            LayoutParameters = new LayoutParams(LayoutParams.MatchParent, LayoutParams.MatchParent, GravityFlags.Center),
        };
        _label.SetTextColor(Color.White);
        _label.SetTypeface(_label.Typeface, TypefaceStyle.Bold);
        _label.Clickable = false;
        _label.Focusable = false;
        AddView(_label);

        UpdateCaption();
    }

    /// <summary>Действительное состояние выхода — только из телеметрии (<c>HwscValues.OutputOn</c>,
    /// TZ §5). <see langword="null"/> — данных ещё нет (только подключились), кнопка не реагирует
    /// на касание, пока первое значение не пришло: не наше дело гадать, что случится по нажатию.</summary>
    public void SetPowerOn(bool? on)
    {
        _powerOn = on;
        if (!_holding) UpdateCaption();
    }

    /// <summary>Обрыв связи во время удержания (TZ §5) — заливка гаснет ДО того, как вызывающий
    /// сам поставит <c>Enabled = false</c>: иначе полузалитая кнопка молча замирала бы вместо
    /// честного «отменено».</summary>
    public void CancelIfHolding()
    {
        if (_holding) CancelHold();
    }

    /// <summary>Гаснет вместе с <c>Enabled</c> (план 1.1 §1.5): кнопка рисует себя сама
    /// (<see cref="Surface"/>), поэтому её не чинит общий приём <c>ViewFactory.EnabledAwareButton</c>
    /// — тот же приём здесь, отдельно. <see cref="View.Alpha"/> гасит уже нарисованное (заливку,
    /// подпись), не залезая в <see cref="UpdateCaption"/>/<see cref="DoneBackground"/>/
    /// <see cref="_actionSent"/>: обрыв связи гасит удержание раньше, через
    /// <see cref="CancelIfHolding"/> (вызывающий обязан звать её первой, TZ §5), так что к моменту
    /// <c>Enabled = false</c> кнопка уже в покое.</summary>
    public override bool Enabled
    {
        get => base.Enabled;
        set
        {
            base.Enabled = value;
            Alpha = value ? 1f : ViewFactory.DisabledAlpha;
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || !Enabled || _powerOn is not { } on) return false;

        switch (e.Action)
        {
            case MotionEventActions.Down:
                _downInside = true;
                _actionSent = false;
                if (!on) StartHold();
                return true;

            case MotionEventActions.Move:
                bool inside = Contains(e.GetX(), e.GetY());
                if (_downInside && !inside)
                {
                    _downInside = false;
                    if (!on) CancelHold();
                }
                return true;

            case MotionEventActions.Up:
                if (_actionSent)
                {
                    // Команда уже ушла удержанием — отпускание ничего не значит, кроме одного:
                    // зелёное подтверждение жеста гаснет, кнопка возвращается к своему цвету.
                    _actionSent = false;
                    _downInside = false;
                    UpdateCaption();
                    return true;
                }
                if (on)
                {
                    if (_downInside) TapTriggered?.Invoke();
                }
                else if (_holding)
                {
                    // Отпустил раньше HoldMs — заливка не успела дойти до конца, значит команда не
                    // ушла (StartHold/анимация сама шлёт HoldCompleted только при 100%, см. ниже).
                    CancelHold();
                }
                _downInside = false;
                return true;

            case MotionEventActions.Cancel:
                if (!on) CancelHold();
                _downInside = false;
                return true;

            default:
                return true;
        }
    }

    private bool Contains(float x, float y) => x >= 0 && x <= Width && y >= 0 && y <= Height;

    private void StartHold()
    {
        _holding = true;
        _animator?.Cancel();
        _surface.Progress = 0f;
        _label.Text = "Удерживайте";

        var animator = ValueAnimator.OfFloat(0f, 1f)!;
        animator.SetDuration(HoldMs);
        animator.Update += (_, args) =>
        {
            float progress = (float)(Java.Lang.Float)args.Animation!.AnimatedValue!;
            _surface.Progress = progress;
            // Полнота заливки — точка «команда ушла», не AnimationEnd: Cancel() тоже долетает до
            // AnimationEnd на некоторых версиях Android, а естественное завершение обязано отличаться
            // от отмены однозначно, а не по счастливой случайности порядка колбэков.
            if (progress >= 1f && _holding)
            {
                _holding = false;
                _actionSent = true;   // палец ещё на кнопке — её отпускание больше не действие
                _surface.Progress = 0f;
                UpdateCaption();
                _surface.BackgroundTint = DoneBackground;   // «можно отпускать», до отпускания
                HoldCompleted?.Invoke();
            }
        };
        _animator = animator;
        animator.Start();
    }

    private void CancelHold()
    {
        if (!_holding) return;
        _holding = false;
        _animator?.Cancel();
        _animator = null;
        _surface.Progress = 0f;
        UpdateCaption();
        HoldCancelled?.Invoke();
    }

    private void UpdateCaption()
    {
        // Пока палец на кнопке после сработавшего удержания, цвет держим зелёным: иначе его
        // затирает первая же телеметрия — прибор включился, пришли VALUES, и подтверждение жеста
        // исчезало раньше, чем человек успевал снять палец (увидено на стенде 14.08.2026).
        if (_actionSent)
        {
            _label.Text = _powerOn == true ? "Отключить питание" : "Подать питание";
            _surface.BackgroundTint = DoneBackground;
            return;
        }

        switch (_powerOn)
        {
            case true:
                _label.Text = "Отключить питание";
                _surface.BackgroundTint = OnBackground;
                break;
            case false:
                // Без приписки «держать N с» (владелец 14.08.2026): кнопка называет действие, а
                // не объясняет, как её нажимать. Про удержание человек узнаёт из самой кнопки —
                // заливка ползёт под пальцем, — а отпустивший рано получает подсказку словами
                // (WriteFeedback.ShowHoldCancelled), и только тогда, когда она нужна.
                _label.Text = "Подать питание";
                _surface.BackgroundTint = OffBackground;
                break;
            default:
                _label.Text = "…";
                _surface.BackgroundTint = UnknownBackground;
                break;
        }
    }

    /// <summary>Фон кнопки (скруглённый прямоугольник) и заливка удержания — своим
    /// <see cref="Canvas"/>, никаких сторонних библиотек. Касаний не ловит: вся механика жеста —
    /// в <see cref="PowerHoldButton"/> самой, эта часть только рисует.</summary>
    private sealed class Surface : View
    {
        private readonly Paint _background = new() { AntiAlias = true };
        private readonly Paint _fill = new() { AntiAlias = true, Color = Color.Rgb(0xD5, 0x5E, 0x00) };
        private readonly RectF _rect = new();
        private readonly Path _clip = new();
        private readonly float _radius;
        private float _progress;

        /// <summary>Радиусы по углам для <c>AddRoundRect</c>: пары X/Y, начиная с левого
        /// верхнего по часовой. Нижние — нули.</summary>
        private float[] TopOnlyRadii => [_radius, _radius, _radius, _radius, 0f, 0f, 0f, 0f];

        public Surface(Context ctx) : base(ctx)
        {
            _radius = DpToPx(ctx, 14f);
            Clickable = false;
            Focusable = false;
        }

        public Color BackgroundTint
        {
            set { _background.Color = value; Invalidate(); }
        }

        public float Progress
        {
            set { _progress = Math.Clamp(value, 0f, 1f); Invalidate(); }
        }

        protected override void OnDraw(Canvas? canvas)
        {
            if (canvas is null || Width <= 0 || Height <= 0) return;
            base.OnDraw(canvas);

            // Скруглены только верхние углы (владелец 14.08.2026): кнопка прибита к нижней
            // кромке экрана, и круглые углы внизу оставляли бы под собой полоску фона — вид
            // «кнопка лежит на полке», а не «кнопка и есть низ экрана».
            _rect.Set(0, 0, Width, Height);
            _clip.Reset();
            _clip.AddRoundRect(_rect, TopOnlyRadii, Path.Direction.Cw!);
            canvas.DrawPath(_clip, _background);

            if (_progress <= 0f) return;

            canvas.Save();
            canvas.ClipPath(_clip);
            canvas.DrawRect(0, 0, Width * _progress, Height, _fill);
            canvas.Restore();
        }

        private static float DpToPx(Context ctx, float dp) => dp * ctx.Resources!.DisplayMetrics!.Density;
    }
}
