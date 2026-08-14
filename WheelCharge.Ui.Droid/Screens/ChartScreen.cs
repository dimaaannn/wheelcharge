using Android.App;
using Android.Views;
using Android.Widget;
using WheelCharge.Protocol;
using WheelCharge.Ui.Droid.Widgets;

namespace WheelCharge.Ui.Droid.Screens;

/// <summary>
/// Полноэкранный график зарядки — владелец 13.08.2026, замечание 3: тап по любой плитке телеметрии
/// открывает его. Решение, принятое тогда и не угаданное молча: прибор не отдаёт историю
/// температуры/КПД/показаний сети — буфер (<see cref="ChargerSession.ChartPoints"/>) несёт только
/// ток/мощность/оценку заряда, те же три кривые, что и мини-график карточки. Отдельного хранения
/// под каждую плитку нет: тот же <see cref="ChargeChartView"/>, просто крупнее и с более глубокой
/// историей (30 минут вместо окна в 48 точек).
/// </summary>
public sealed class ChartScreen
{
    private readonly Activity _activity;
    private readonly ChargerSession _session;

    private readonly TextView _connectionHeader;
    private readonly ChargeChartView _chart;
    private readonly TextView _legendCurrent;
    private readonly TextView _legendPower;
    private readonly TextView _legendCharge;

    public ChartScreen(Activity activity, ChargerSession session)
    {
        _activity = activity;
        _session = session;

        var content = ViewFactory.VerticalLayout(activity);
        content.LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);

        _connectionHeader = ViewFactory.Label(activity, "…", 14);
        content.AddView(_connectionHeader);

        // Холст забирает всё, что осталось после шапки/легенды (вес 1) — крупный график вместо
        // тесной карточки главного экрана, это и есть смысл полноэкранного вида.
        _chart = new ChargeChartView(activity)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f),
        };
        content.AddView(_chart);

        content.AddView(ChartLegend.Build(activity, 12f, out _legendCurrent, out _legendPower, out _legendCharge));

        Root = content;
    }

    public View Root { get; }

    public void Attach()
    {
        _session.ConnectionChanged += OnConnectionChanged;
        _session.ConfigUpdated += OnConfigUpdated;
        _session.ValuesUpdated += OnValuesUpdated;
        _session.EnterForeground(); // график живой, пока экран виден
        RefreshConnectionState();
        Render();
    }

    public void Detach()
    {
        _session.LeaveForeground();
        _session.ConnectionChanged -= OnConnectionChanged;
        _session.ConfigUpdated -= OnConfigUpdated;
        _session.ValuesUpdated -= OnValuesUpdated;
    }

    private void OnConnectionChanged() => _activity.RunOnUiThread(() => { RefreshConnectionState(); Render(); });
    private void OnConfigUpdated(HwscConfig _) => _activity.RunOnUiThread(Render);
    private void OnValuesUpdated(HwscValues _) => _activity.RunOnUiThread(Render);

    private void RefreshConnectionState() =>
        _connectionHeader.Text = _session.IsConnected ? $"● GULI Charger — {_session.DeviceAddress}" : "○ связь потеряна";

    private void Render()
    {
        var points = _session.ChartPoints; // вся история буфера — не окно мини-графика карточки
        _chart.SetData(points, ConfigValue.TryRead(ConfigFields.OutputCurrent, _session.LastConfig));
        ChartLegend.Render(points, _legendCurrent, _legendPower, _legendCharge);
    }
}
