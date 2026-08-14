using Android.App;
using Android.Views;
using Android.Widget;
using WheelCharge.Ui.Droid.Widgets;

namespace WheelCharge.Ui.Droid.Screens;

/// <summary>
/// Лента разговора с прибором (docs/APP-DESIGN.md §6) — отдельным экраном: лог нужен изредка («что-то
/// пошло не так») и не должен занимать четверть главного экрана постоянно. Переключатель «сырые
/// байты» и «Очистить» — здесь же.
/// </summary>
public sealed class LogScreen
{
    private readonly ChargerSession _session;
    private readonly Switch _rawSwitch;
    private readonly TextView _logView;
    private readonly ScrollView _logScroll;

    public LogScreen(Activity activity, ChargerSession session)
    {
        _session = session;

        var content = ViewFactory.VerticalLayout(activity);
        content.AddView(ViewFactory.SectionHeader(activity, "Лог"));

        var rawRow = ViewFactory.HorizontalLayout(activity);
        // Значение хранит сам лог (UiHwscLog.RawEnabled) — переживает переход между экранами и
        // пересоздание Activity. «Сырые байты нужны ровно тогда, когда уже пошло не так» —
        // постфактум включать поздно (владелец, 13.08.2026).
        _rawSwitch = new Switch(activity) { Checked = session.Log.RawEnabled };
        _rawSwitch.CheckedChange += (_, _) => session.Log.RawEnabled = _rawSwitch.Checked;
        rawRow.AddView(_rawSwitch);
        rawRow.AddView(ViewFactory.Label(activity, "сырые байты"));
        content.AddView(rawRow);

        var clearButton = ViewFactory.ActionButton(activity, "Очистить");
        clearButton.Click += (_, _) => session.Log.Clear();
        content.AddView(clearButton);

        _logView = new TextView(activity) { TextSize = 12 };
        _logScroll = new ScrollView(activity)
        {
            LayoutParameters = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MatchParent, LinearLayout.LayoutParams.MatchParent),
        };
        _logScroll.AddView(_logView);
        content.AddView(_logScroll);

        Root = content;
    }

    public View Root { get; }

    /// <summary>Лог держит сырую ссылку на View, пока привязан, — отвязка обязательна раньше, чем
    /// экран отпустят (см. <see cref="Logging.UiHwscLog.Bind"/>).</summary>
    public void Attach() => _session.Log.Bind(_logView, _logScroll);

    public void Detach() => _session.Log.Unbind();
}
