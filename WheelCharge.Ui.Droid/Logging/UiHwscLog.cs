using Android.OS;
using Android.Widget;
using WheelCharge.Protocol;
using AndroidLog = Android.Util.Log;

namespace WheelCharge.Ui.Droid.Logging;

/// <summary>
/// Мост <c>IHwscLog</c> библиотеки на logcat и (пока привязан) на экранную ленту — единственная
/// реализация на всё приложение, живёт в <c>ChargerSession</c>, не в Activity: экран прибора
/// может пересоздаться (поворот, возврат со страницы подключения), а история разговора с
/// прибором — нет.
/// <para>
/// Кому показывать ленту прямо сейчас — решает <see cref="Bind"/>/<see cref="Unbind"/>, а не
/// конструктор: держать сырую ссылку на View чужого, уже закрытого экрана — путь к падению.
/// Вызывающий обязан отвязаться в своём <c>OnStop</c>/<c>OnDestroy</c>.
/// </para>
/// <para>
/// Notify и колбэки GATT приходят в чужом (binder) потоке — <see cref="Action"/>/<see cref="Raw"/>
/// сами уходят в UI-поток через <see cref="Handler"/> на главном Looper'е.
/// </para>
/// </summary>
public sealed class UiHwscLog : IHwscLog
{
    private const int MaxLines = 500; // лента прокручиваемая, но не безграничная

    private readonly Handler _uiHandler = new(Looper.MainLooper!);
    private readonly List<string> _lines = [];
    private readonly object _lock = new();

    private TextView? _view;
    private ScrollView? _scroll;

    /// <summary>Переключатель «сырые байты» — состояние держит лог, не экран: экран может
    /// пересоздаться, решение «показывать ли сырое» переживает это пересоздание. Включён по
    /// умолчанию — но теперь по умолчанию ЗДЕСЬ, не в переключателе экрана: лог переехал на
    /// отдельный экран (docs/APP-DESIGN.md §6), который открывают не всегда, а «сырые байты нужны
    /// ровно тогда, когда уже пошло не так» — постфактум включать поздно, ждать первого визита
    /// на экран лога для этого нельзя (владелец, 13.08.2026). Пишет ВСЕ запросы и ответы без
    /// изъятий, включая тело check_pass — владелец отменил редактирование пароля из сырого лога
    /// явно.</summary>
    public bool RawEnabled { get; set; } = true;

    public bool WantsRawFrames => RawEnabled;

    public void Action(string message) => Append(message);

    public void Raw(HwscLogDirection direction, string hex) =>
        Append($"    {(direction == HwscLogDirection.Tx ? "→" : "←")} {hex}");

    /// <summary>Привязать экран к ленте: старое содержимое сразу выводится, дальше пишется вживую.</summary>
    public void Bind(TextView view, ScrollView scroll)
    {
        _view = view;
        _scroll = scroll;
        string snapshot;
        lock (_lock) snapshot = string.Join('\n', _lines);
        _uiHandler.Post(() =>
        {
            view.Text = snapshot;
            scroll.ScrollTo(0, view.Bottom);
        });
    }

    /// <summary>Отвязать — обязательно перед тем, как отпустить View (OnStop/OnDestroy экрана).</summary>
    public void Unbind()
    {
        _view = null;
        _scroll = null;
    }

    public void Clear()
    {
        lock (_lock) _lines.Clear();
        var view = _view;
        if (view is not null) _uiHandler.Post(() => view.Text = "");
    }

    private void Append(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        AndroidLog.Info("Hwsc", line);

        string? snapshot = null;
        lock (_lock)
        {
            _lines.Add(line);
            if (_lines.Count > MaxLines) _lines.RemoveAt(0);
            if (_view is not null) snapshot = string.Join('\n', _lines);
        }

        if (snapshot is null) return; // никто сейчас не смотрит — не тратим переход в UI-поток

        _uiHandler.Post(() =>
        {
            var view = _view;
            var scroll = _scroll;
            if (view is null || scroll is null) return; // отвязались, пока сообщение летело в очередь
            view.Text = snapshot;
            scroll.ScrollTo(0, view.Bottom);
        });
    }
}
