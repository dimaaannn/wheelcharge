using Android.App;
using Android.Views;
using Android.Widget;
using WheelCharge.Protocol;
using WheelCharge.Ui.Droid.Widgets;

namespace WheelCharge.Ui.Droid.Screens;

/// <summary>
/// «Полный список показаний» (docs/APP-DESIGN.md §2, врезка, п.5) — то, что прибор МЕРИТ, целиком.
/// Главный экран держит только напряжение/ток/выход, весь прочий список телеметрии живёт здесь,
/// чтобы не заслонять уставки и наборы. Только чтение — здесь нечего писать.
/// </summary>
public sealed class ReadingsScreen
{
    // Библиотека отдаёт технические имена полей (HwscValues.ToFields — для отладочного вывода,
    // docs/FIELD-MAP-VALUES.md), человеку показываем русские названия величин, не идентификаторы кода.
    private static readonly Dictionary<string, string> FieldLabels = new()
    {
        ["InputVoltage"] = "Входное напряжение",
        ["InputCurrent"] = "Входной ток",
        ["InputFrequency"] = "Входная частота",
        ["Temperature"] = "Температура, основной датчик",
        ["Temperature1"] = "Температура, второй датчик",
        ["OutputVoltage"] = "Выходное напряжение",
        ["OutputCurrent"] = "Выходной ток",
        ["CurrentControlPercent"] = "Точка регулирования тока",
        ["Efficiency"] = "КПД",
        ["OutputOn"] = "Выход питания",
        ["ChargedAmpHours"] = "Заряжено, ампер-часы",
        ["ChargedWattHours"] = "Заряжено, ватт-часы",
        ["ModuleCount"] = "Число модулей",
    };

    private readonly Activity _activity;
    private readonly ChargerSession _session;
    private readonly TextView _connectionHeader;
    private readonly LinearLayout _valuesLayout;

    public ReadingsScreen(Activity activity, ChargerSession session)
    {
        _activity = activity;
        _session = session;

        var content = ViewFactory.VerticalLayout(activity);

        _connectionHeader = ViewFactory.Label(activity, "…", 16);
        content.AddView(_connectionHeader);
        content.AddView(ViewFactory.Divider(activity));

        content.AddView(ViewFactory.SectionHeader(activity, "Показания прибора"));
        _valuesLayout = ViewFactory.VerticalLayout(activity);
        content.AddView(_valuesLayout);

        var root = new ScrollView(activity);
        root.AddView(content);
        Root = root;

        if (_session.LastValues is { } values) Render(values);
    }

    public View Root { get; }

    public void Attach()
    {
        _session.ConnectionChanged += OnConnectionChanged;
        _session.ValuesUpdated += OnValuesUpdated;
        _session.EnterForeground(); // живая телеметрия — опрос нужен, пока экран виден
        RefreshConnectionState();
        if (_session.LastValues is { } values) Render(values);
    }

    public void Detach()
    {
        _session.LeaveForeground();
        _session.ConnectionChanged -= OnConnectionChanged;
        _session.ValuesUpdated -= OnValuesUpdated;
    }

    private void OnConnectionChanged() => _activity.RunOnUiThread(RefreshConnectionState);
    private void OnValuesUpdated(HwscValues values) => _activity.RunOnUiThread(() => Render(values));

    private void RefreshConnectionState() =>
        _connectionHeader.Text = _session.IsConnected ? $"● GULI Charger — {_session.DeviceAddress}" : "○ связь потеряна";

    private void Render(HwscValues values)
    {
        _valuesLayout.RemoveAllViews();
        foreach (var f in values.ToFields())
        {
            string label = FieldLabels.GetValueOrDefault(f.Name, f.Name);
            string value = f.Value is bool on ? (on ? "включён" : "выключен") : f.Value.ToString() ?? "";
            _valuesLayout.AddView(ViewFactory.Row(_activity, f.Unit.Length == 0 ? $"{label} = {value}" : $"{label} = {value} {f.Unit}"));
        }
        _valuesLayout.AddView(ViewFactory.Row(_activity, $"Входная мощность = {values.InputPower:0.0} Вт (вычислено)"));
        _valuesLayout.AddView(ViewFactory.Row(_activity, $"Выходная мощность = {values.OutputPower:0.0} Вт (вычислено)"));
    }
}
