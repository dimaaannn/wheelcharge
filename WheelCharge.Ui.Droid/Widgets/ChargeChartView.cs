using Android.Content;
using Android.Graphics;
using Android.Views;
using WheelCharge.App.Charging;
using Path = Android.Graphics.Path;

namespace WheelCharge.Ui.Droid.Widgets;

/// <summary>
/// Три кривые графика зарядки (TZ-main-screen.md §7) — свой <see cref="View"/> с <see cref="Canvas"/>,
/// без сторонних библиотек. Точка на успешный опрос VALUES (раз в секунду), окно — сколько точек ей
/// дали: карточка на главном экране кормит окном последних 48 (<c>ChargerSession.RecentChartPoints</c>),
/// полноэкранный вид (<c>ChartScreen</c>, владелец 13.08.2026 замечание 3) — всей историей буфера
/// (<c>ChargerSession.ChartPoints</c>), тот же рисовальщик для обоих. Только линии и три
/// направляющие — осей, подписей значений, зума и жестов здесь нет и не будет (docs/APP-MAIN-PLAN.md
/// шаг 2: «это не приборная панель основного приложения»). Числа и легенда — рядом, обычными
/// виджетами (<c>MainScreen</c>/<c>ChartScreen</c>), не нарисованы
/// поверх холста.
/// <para>Касаний не ловит — это подсказка, а не орган управления.</para>
/// </summary>
public sealed class ChargeChartView : View
{
    private readonly Paint _guide = new() { AntiAlias = true };
    private readonly Paint _currentPaint = new() { AntiAlias = true };
    private readonly Paint _powerPaint = new() { AntiAlias = true };
    private readonly Paint _chargePaint = new() { AntiAlias = true };
    private readonly Paint _chargeFill = new() { AntiAlias = true };
    private readonly Path _path = new();

    private IReadOnlyList<ChartPoint> _points = [];
    private float? _currentSetpoint;

    public ChargeChartView(Context ctx) : base(ctx)
    {
        Clickable = false;
        Focusable = false;

        float strokeWidth = DpToPx(ctx, 1.6f);

        _guide.Color = Color.Argb(15, 255, 255, 255); // rgba(255,255,255,.06), TZ §7
        _guide.StrokeWidth = DpToPx(ctx, 1f);

        _currentPaint.SetStyle(Paint.Style.Stroke);
        _currentPaint.StrokeWidth = strokeWidth;
        _currentPaint.StrokeCap = Paint.Cap.Round;
        _currentPaint.Color = ThemeColors.ChartCurrent(ctx);

        _powerPaint.SetStyle(Paint.Style.Stroke);
        _powerPaint.StrokeWidth = strokeWidth;
        _powerPaint.StrokeCap = Paint.Cap.Round;
        _powerPaint.Color = ThemeColors.Warn(ctx);

        _chargePaint.SetStyle(Paint.Style.Stroke);
        _chargePaint.StrokeWidth = strokeWidth;
        _chargePaint.StrokeCap = Paint.Cap.Round;
        _chargePaint.Color = ThemeColors.Good(ctx);

        _chargeFill.SetStyle(Paint.Style.Fill);
        _chargeFill.Color = ThemeColors.Good(ctx);
        _chargeFill.Alpha = 36; // 12–16 % прозрачности (TZ §7) ≈ 36/255
    }

    /// <summary>
    /// Свежие точки (<c>ChargerSession.ChartPoints</c>) и текущая уставка тока — та задаёт
    /// диапазон Y кривой тока (TZ §7: «0…6 А, или max(6, уставка×1.2)»). Зовётся при каждом
    /// <c>ValuesUpdated</c>/<c>ConfigUpdated</c> — дальше рисует сама себя.
    /// </summary>
    public void SetData(IReadOnlyList<ChartPoint> points, float? currentSetpoint)
    {
        _points = points;
        _currentSetpoint = currentSetpoint;
        Invalidate();
    }

    protected override void OnDraw(Canvas? canvas)
    {
        if (canvas is null) return;
        base.OnDraw(canvas);

        float w = Width, h = Height;
        if (w <= 0 || h <= 0) return;

        // Три направляющие — не оси, просто ровный фон-сетка (TZ §7), без чисел рядом.
        for (int i = 1; i <= 3; i++)
        {
            float y = h * i / 4f;
            canvas.DrawLine(0, y, w, y, _guide);
        }

        if (_points.Count < 2) return;

        float currentMax = MathF.Max(6f, (_currentSetpoint ?? 0f) * 1.2f);
        DrawCurve(canvas, w, h, Select(_points, p => p.Current), 0f, currentMax, _currentPaint, null);

        float powerPeak = 0f;
        foreach (var p in _points) powerPeak = MathF.Max(powerPeak, p.Power);
        float powerMax = MathF.Max(520f, powerPeak * 1.15f);
        DrawCurve(canvas, w, h, Select(_points, p => p.Power), 0f, powerMax, _powerPaint, null);

        // Заряд рисуется, только когда ВСЕ точки окна умеют посчитать процент (TZ §7: «если
        // поставить процент нечем... кривая заряда не рисуется») — частичная кривая с дырами
        // читалась бы как «данные пропали», а не «считать начали позже».
        bool allHavePercent = true;
        foreach (var p in _points) { if (p.ChargePercent is null) { allHavePercent = false; break; } }
        if (allHavePercent)
            DrawCurve(canvas, w, h, Select(_points, p => p.ChargePercent!.Value), 0f, 100f, _chargePaint, _chargeFill);
    }

    private static float[] Select(IReadOnlyList<ChartPoint> points, Func<ChartPoint, float> selector)
    {
        var result = new float[points.Count];
        for (int i = 0; i < points.Count; i++) result[i] = selector(points[i]);
        return result;
    }

    private void DrawCurve(Canvas canvas, float w, float h, float[] values, float min, float max, Paint line, Paint? fill)
    {
        int n = values.Length;
        if (n < 2) return;
        float range = max - min;
        if (range <= 0f) range = 1f;

        float X(int i) => w * i / (n - 1);
        float Y(float v) => h - Math.Clamp((v - min) / range, 0f, 1f) * h;

        _path.Reset();
        _path.MoveTo(X(0), Y(values[0]));
        for (int i = 1; i < n; i++) _path.LineTo(X(i), Y(values[i]));

        if (fill is not null)
        {
            using var fillPath = new Path(_path);
            fillPath.LineTo(X(n - 1), h);
            fillPath.LineTo(X(0), h);
            fillPath.Close();
            canvas.DrawPath(fillPath, fill);
        }

        canvas.DrawPath(_path, line);
    }

    private static float DpToPx(Context ctx, float dp) => dp * ctx.Resources!.DisplayMetrics!.Density;
}
