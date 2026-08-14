using System.Globalization;
using Android.App;
using Android.Views;
using Android.Widget;
using WheelCharge.App.Charging;
using WheelCharge.Ui.Droid.Widgets;

namespace WheelCharge.Ui.Droid.Screens;

/// <summary>Легенда графика — три подписи с последними числами кривых. Одна на оба места, где
/// рисуется график (карточка главного экрана и полноэкранный вид): до разведения шва это были две
/// копии, и цвета/слова в них уже начинали расходиться.</summary>
internal static class ChartLegend
{
    public static View Build(Activity activity, float textSize, out TextView current, out TextView power, out TextView charge)
    {
        var row = ViewFactory.HorizontalLayout(activity);
        int gap = (int)ViewFactory.Dp(activity, 16);
        int pad = (int)ViewFactory.Dp(activity, 4);

        current = ViewFactory.Label(activity, "ток —", textSize);
        current.SetTextColor(ThemeColors.ChartCurrent(activity));
        row.AddView(current);

        power = ViewFactory.Label(activity, "мощность —", textSize);
        power.SetTextColor(ThemeColors.Warn(activity));
        power.SetPadding(gap, pad, 0, pad);
        row.AddView(power);

        charge = ViewFactory.Label(activity, "заряд —", textSize);
        charge.SetTextColor(ThemeColors.Good(activity));
        charge.SetPadding(gap, pad, 0, pad);
        row.AddView(charge);

        return row;
    }

    public static void Render(IReadOnlyList<ChartPoint> points, TextView current, TextView power, TextView charge)
    {
        if (points.Count == 0)
        {
            current.Text = "ток —";
            power.Text = "мощность —";
            charge.Text = "заряд —";
            return;
        }

        var last = points[^1];
        current.Text = $"ток {last.Current.ToString("0.00", CultureInfo.InvariantCulture)} А";
        power.Text = $"мощность {last.Power.ToString("0", CultureInfo.InvariantCulture)} Вт";
        charge.Text = last.ChargePercent is { } p ? $"заряд {p.ToString("0", CultureInfo.InvariantCulture)} %" : "заряд —";
    }
}
