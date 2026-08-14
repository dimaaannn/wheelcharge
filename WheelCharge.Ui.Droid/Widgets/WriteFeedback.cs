using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using WheelCharge.Protocol;

namespace WheelCharge.Ui.Droid.Widgets;

/// <summary>Исход одной записи — тот же приём для ручной правки и для наборов
/// (TZ-main-screen.md §6): «принято» / «отвергнуто прибором» / «нет ответа». Первые два
/// прибор сказал сам, третье — тайм-аут либо обрыв связи до ответа; владелец 13.08.2026 просил
/// различать их прямо словами, это разные беды и лечатся по-разному.</summary>
public enum WriteOutcome { Accepted, Rejected, NoResponse }

/// <summary>
/// Общий помощник «записать и показать словами, что вышло» — стиль сообщения (и, что важнее,
/// стиль ЗАМЕТНОСТИ неудачи) не должен разъезжаться по экранам. Точные формулировки — по
/// TZ-main-screen.md §6, кроме служебных полей «Ещё настроек» (<see cref="Show(TextView,WriteOutcome)"/>),
/// для которых ТЗ отдельных слов не задаёт.
/// </summary>
/// <remarks>
/// Владелец 13.08.2026, отдельным уточнением (сохраняется и в этой редакции слов — ТЗ говорит
/// «принцип сохраняется», не «отменяется»): неудача (отвергнуто / нет ответа / не число) обязана
/// быть **заметнее** обычного «принято» — не тихая строка, которую можно проглядеть. Здесь это
/// цвет фона + жирный шрифт для всех трёх неудач; «принято»/«отменено» — обычным текстом без
/// фона, разными цветами роли (<see cref="ThemeColors.Good"/>/<see cref="ThemeColors.Muted"/>).
/// </remarks>
public static class WriteFeedback
{
    // BadBackground — свой непрозрачный фон с белым текстом (Emphasize), от темы не зависит.
    // Цвета текста без своего фона — идут через ThemeColors (капкан «тёмное по тёмному»).
    private static readonly Color BadBackground = Color.Rgb(0xC6, 0x28, 0x28);

    /// <summary>Один обмен с прибором, приведённый к трём исходам — таймаут/обрыв связи и любое
    /// другое исключение транспорта одинаково читаются как «нет ответа»: пользователю всё равно,
    /// какое именно системное исключение всплыло, ему важно «прибор не откликнулся».</summary>
    public static async Task<WriteOutcome> ExecuteAsync(Func<CancellationToken, Task<WriteResult>> write, CancellationToken ct, TimeSpan timeout)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            var result = await write(cts.Token).ConfigureAwait(false);
            return result.Acked ? WriteOutcome.Accepted : WriteOutcome.Rejected;
        }
        catch
        {
            return WriteOutcome.NoResponse;
        }
    }

    /// <summary>«…: записываю…» — до ответа (TZ §6: «напряжение: записываю…» / «ток: записываю…»
    /// у уставок, «подаю питание…» / «отключаю питание…» у выхода). Нейтральный цвет, не заметный
    /// сам по себе — это ожидание, не итог.</summary>
    public static void ShowPending(TextView status, string text = "запись…")
    {
        status.Visibility = ViewStates.Visible;
        status.Text = text;
        Plain(status, ThemeColors.Neutral);
    }

    /// <summary>Ввод не число — до всякого обращения к прибору (TZ §6: «не число — не записано»).
    /// Того же веса, что неудача записи: человеку всё равно, на каком шаге не вышло.</summary>
    public static void ShowInputError(TextView status)
    {
        status.Visibility = ViewStates.Visible;
        status.Text = "не число — не записано";
        Emphasize(status);
    }

    /// <summary>
    /// Итог записи одной уставки (TZ §6) — «напряжение задано 72.50 В» / «прибор отверг запись
    /// напряжения» / «нет ответа от прибора». Согласование рода/падежа у разных полей разное
    /// («напряжение задано», но «ток задан») — собрать его здесь общей грамматикой ради двух слов
    /// не стоило бы, поэтому готовую фразу «принято» составляет вызывающий, а «отказ» здесь строится
    /// из имени поля в родительном падеже (<paramref name="subjectGenitive"/> — «напряжения», «тока»).
    /// </summary>
    public static void ShowSetpointOutcome(TextView status, WriteOutcome outcome, string acceptedText, string subjectGenitive)
    {
        status.Visibility = ViewStates.Visible;
        switch (outcome)
        {
            case WriteOutcome.Accepted:
                status.Text = acceptedText;
                Plain(status, ThemeColors.Good);
                break;
            case WriteOutcome.Rejected:
                status.Text = "прибор отверг запись " + subjectGenitive;
                Emphasize(status);
                break;
            case WriteOutcome.NoResponse:
                status.Text = "нет ответа от прибора";
                Emphasize(status);
                break;
        }
    }

    /// <summary>Итог записи выхода питания (TZ §6) — «питание включено» / «питание выключено» на
    /// успехе, тот же общий отказ/нет-ответа, что у уставок.</summary>
    public static void ShowOutputOutcome(TextView status, WriteOutcome outcome, bool turnOn)
    {
        status.Visibility = ViewStates.Visible;
        switch (outcome)
        {
            case WriteOutcome.Accepted:
                status.Text = turnOn ? "питание включено" : "питание выключено";
                Plain(status, ThemeColors.Good);
                break;
            case WriteOutcome.Rejected:
                status.Text = "прибор отверг команду питания";
                Emphasize(status);
                break;
            case WriteOutcome.NoResponse:
                status.Text = "нет ответа от прибора";
                Emphasize(status);
                break;
        }
    }

    /// <summary>Удержание кнопки питания прервано — отпустили раньше срока, палец ушёл за
    /// пределы, либо связь оборвалась (TZ §5/§6: «отменено — питание не менялось»). Не неудача
    /// записи: прибор вообще не тронут, поэтому цвет спокойный (<c>Muted</c>), без фона.</summary>
    public static void ShowHoldCancelled(TextView status)
    {
        status.Visibility = ViewStates.Visible;
        status.Text = "отпущено раньше времени — питание не менялось, удерживайте кнопку до конца заливки";
        Plain(status, ThemeColors.Muted);
    }

    /// <summary>Универсальный итог записи — для полей вне TZ-main-screen.md §6 (десять служебных
    /// ручек «Ещё настроек», калибровки и т.п.): без формулировки под конкретное поле, но с тем же
    /// законом заметности неудачи.</summary>
    public static void Show(TextView status, WriteOutcome outcome)
    {
        status.Visibility = ViewStates.Visible;
        switch (outcome)
        {
            case WriteOutcome.Accepted:
                status.Text = "принято";
                Plain(status, ThemeColors.Good);
                break;
            case WriteOutcome.Rejected:
                status.Text = "прибор отверг запись";
                Emphasize(status);
                break;
            case WriteOutcome.NoResponse:
                status.Text = "нет ответа от прибора";
                Emphasize(status);
                break;
        }
    }

    /// <summary>Готовая сводная строка набора (TZ §6) — по имени и исходу каждой пары, без права
    /// соврать серединой: «частично» без имени поля запрещено владельцем.</summary>
    /// <param name="presetName">Имя набора — входит в саму фразу («набор «Sherman» применён…»).</param>
    /// <param name="results">Поле → исход, в порядке записи.</param>
    public static string SummarizePreset(string presetName, IReadOnlyList<(string Name, WriteOutcome Outcome)> results)
    {
        if (results.Count == 0 || results.All(r => r.Outcome != WriteOutcome.Accepted))
            return $"набор «{presetName}» не применён";

        if (results.All(r => r.Outcome == WriteOutcome.Accepted))
        {
            string names = results.Count == 1 ? results[0].Name : string.Join(" и ", results.Select(r => r.Name));
            string verb = results.Count == 1 ? ParticipleAccepted(results[0].Name) : "заданы";
            return $"набор «{presetName}» применён: {names} {verb}";
        }

        var parts = results.Select(r => r.Outcome == WriteOutcome.Accepted
            ? $"{r.Name} {ParticipleAccepted(r.Name)}"
            : $"{r.Name} — {Word(r.Outcome)}");
        return $"набор «{presetName}»: " + string.Join(", ", parts);
    }

    /// <summary>
    /// Итог записи нескольких уставок подряд — без обёртки «набор такой-то»: так говорит диалог,
    /// открытый тапом по карточке питания, где набора нет вовсе, а есть два поля.
    /// </summary>
    public static string SummarizeSetpoints(IReadOnlyList<(string Name, WriteOutcome Outcome)> results)
    {
        if (results.Count == 0) return "нечего записывать";

        if (results.All(r => r.Outcome == WriteOutcome.Accepted))
        {
            if (results.Count == 1) return $"{results[0].Name} {ParticipleAccepted(results[0].Name)}";
            return string.Join(" и ", results.Select(r => r.Name)) + " заданы";
        }

        var parts = results.Select(r => r.Outcome == WriteOutcome.Accepted
            ? $"{r.Name} {ParticipleAccepted(r.Name)}"
            : $"{r.Name} — {Word(r.Outcome)}");
        return string.Join(", ", parts);
    }

    /// <summary>Стилизация готовой сводной строки — тот же закон заметности: «применено» тихим
    /// цветом, всё прочее — жирным на цветном фоне.</summary>
    public static void ShowSummary(TextView status, string text, bool allAccepted)
    {
        status.Visibility = ViewStates.Visible;
        status.Text = text;
        if (allAccepted) Plain(status, ThemeColors.Good);
        else Emphasize(status);
    }

    private static string ParticipleAccepted(string subject) => subject switch
    {
        "напряжение" => "задано",
        "ток" => "задан",
        _ => "задано",
    };

    private static string Word(WriteOutcome o) => o switch
    {
        WriteOutcome.Rejected => "отвергнуто",
        WriteOutcome.NoResponse => "нет ответа",
        _ => "задано",
    };

    private static void Plain(TextView status, Func<Context, Color> colorRole)
    {
        status.SetTypeface(status.Typeface, TypefaceStyle.Normal);
        status.SetTextColor(colorRole(status.Context!));
        status.SetBackgroundColor(Color.Transparent);
        status.SetPadding(0, 4, 0, 4); // те же паддинги, что у ViewFactory.Label — сброс после Emphasize
    }

    private static void Emphasize(TextView status)
    {
        status.SetTypeface(status.Typeface, TypefaceStyle.Bold);
        status.SetTextColor(Color.White);
        status.SetBackgroundColor(BadBackground);
        status.SetPadding(12, 6, 12, 6);
    }
}
