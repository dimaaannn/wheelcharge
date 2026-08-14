using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using WheelCharge.App.Charging;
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

    /// <summary>
    /// Сколько живут сообщения, прежде чем убраться самим. Владелец 14.08.2026: «надо убирать
    /// сообщения, а не оставлять их висеть» — уходят <b>все</b>, разница только в сроке.
    /// <para>
    /// Отказу прибора времени больше: он редкий, важный, и человек мог отвернуться. Но и он
    /// уходит — иначе строка доживает до конца зарядки и перестаёт означать «сейчас», а экран
    /// остаётся про давнюю неудачу вместо прибора.
    /// </para>
    /// </summary>
    private static readonly TimeSpan SoftLifetime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan FailureLifetime = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Прячет строку через заданный срок, если к тому времени в ней всё ещё тот же текст.
    /// Сравнение с текстом — не прихоть: за эти секунды человек успевает нажать ещё раз, и таймер
    /// старого сообщения не должен гасить свежий ответ.
    /// </summary>
    private static void HideLater(TextView status, TimeSpan? after = null)
    {
        string shown = status.Text ?? "";
        status.PostDelayed(() =>
        {
            // Гасим ТЕКСТ, а не саму строку: полоса под кнопкой должна стоять на месте. Пока
            // строка то появлялась, то исчезала, нижняя полка меняла высоту, экран под ней
            // дёргался, и сообщение не успевали прочесть — владелец 14.08.2026 назвал это
            // мельканием, и был прав.
            if ((status.Text ?? "") == shown)
            {
                status.Text = "";
                Plain(status, ThemeColors.Muted);
            }
        }, (long)(after ?? SoftLifetime).TotalMilliseconds);
    }

    /// <summary>«…: записываю…» — до ответа (TZ §6: «напряжение: записываю…» / «ток: записываю…»
    /// у уставок, «подаю питание…» / «отключаю питание…» у выхода). Нейтральный цвет, не заметный
    /// сам по себе — это ожидание, не итог.</summary>
    public static void ShowPending(TextView status, string text = "запись…")
    {
        status.Text = text;
        Plain(status, ThemeColors.Neutral);
    }

    /// <summary>Ввод не число — до всякого обращения к прибору (TZ §6: «не число — не записано»).
    /// «Мягкая» неудача (см. <see cref="FailureLifetime"/>) — прибор тут ни при чём, плашка
    /// убирается сама.</summary>
    public static void ShowInputError(TextView status)
    {
        status.Text = "не число — не записано";
        Emphasize(status);
        HideLater(status);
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
        switch (outcome)
        {
            case WriteOutcome.Accepted:
                status.Text = acceptedText;
                Plain(status, ThemeColors.Good);
                break;
            case WriteOutcome.Rejected:
                status.Text = "прибор отверг запись " + subjectGenitive;
                Emphasize(status);
                HideLater(status, FailureLifetime);
                break;
            case WriteOutcome.NoResponse:
                status.Text = "нет ответа от прибора";
                Emphasize(status);
                HideLater(status);
                break;
        }
    }

    /// <summary>Итог записи выхода питания (TZ §6) — «питание включено» / «питание выключено» на
    /// успехе, тот же общий отказ/нет-ответа, что у уставок.</summary>
    public static void ShowOutputOutcome(TextView status, WriteOutcome outcome, bool turnOn)
    {
        switch (outcome)
        {
            case WriteOutcome.Accepted:
                // Об удавшемся переключении не говорим ни слова (владелец 14.08.2026): состояние
                // и так написано в карточке «ПИТАНИЕ» крупно, и на самой кнопке — «Отключить
                // питание» значит, что оно включено. Третья надпись о том же отъедала строку у
                // экрана, где место дорого. Отказы остаются: о них не догадаешься по виду.
                status.Text = "";
                Plain(status, ThemeColors.Muted);
                break;
            case WriteOutcome.Rejected:
                status.Text = "прибор отверг команду питания";
                Emphasize(status);
                HideLater(status, FailureLifetime);
                break;
            case WriteOutcome.NoResponse:
                status.Text = "нет ответа от прибора";
                Emphasize(status);
                HideLater(status);
                break;
        }
    }

    /// <summary>Удержание кнопки питания прервано — отпустили раньше срока, палец ушёл за
    /// пределы, либо связь оборвалась (TZ §5/§6: «отменено — питание не менялось»). Не неудача
    /// записи: прибор вообще не тронут, поэтому цвет спокойный (<c>Muted</c>), без фона.</summary>
    public static void ShowHoldCancelled(TextView status)
    {
        status.Text = "отпущено раньше времени — питание не менялось, удерживайте кнопку до конца заливки";
        Plain(status, ThemeColors.Muted);
    }

    /// <summary>Универсальный итог записи — для полей вне TZ-main-screen.md §6 (десять служебных
    /// ручек «Ещё настроек», калибровки и т.п.): без формулировки под конкретное поле, но с тем же
    /// законом заметности неудачи.</summary>
    public static void Show(TextView status, WriteOutcome outcome)
    {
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
                HideLater(status);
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
    /// <param name="anyRejected">Хотя бы одна уставка отвергнута прибором явно (не «нет ответа») —
    /// такая строка живёт дольше: отказ важнее и его могли не застать. Но и она уходит.</param>
    public static void ShowSummary(TextView status, string text, bool allAccepted, bool anyRejected)
    {
        status.Text = text;
        if (allAccepted)
        {
            Plain(status, ThemeColors.Good);
            HideLater(status);
            return;
        }

        Emphasize(status);
        HideLater(status, anyRejected ? FailureLifetime : SoftLifetime);
    }

    /// <summary>
    /// Подсветка поля вводом: число красное, когда явно выходит за предел, который назвал сам
    /// прибор (<c>ConfigFields.MaxVoltage</c>/<c>MaxCurrentSingle</c> из CONFIG) — пометка, не
    /// запрет (владелец 14.08.2026): «Записать» эта подсветка не блокирует, решает прибор.
    /// Предел неизвестен (<paramref name="limit"/> вернул <c>null</c>) — поле не красится вовсе:
    /// своих пределов не выдумываем.
    /// <para>
    /// <paramref name="limit"/> — делегат, не число: предел приходит вместе с CONFIG и может
    /// смениться (переподключение к другому прибору), пока диалог ещё открыт. Возвращённое
    /// действие вызывающий дёргает сам, когда знает, что предел мог обновиться — так подсветка
    /// остаётся живой без своей подписки на события внутри этого класса.
    /// </para>
    /// </summary>
    public static Action WatchDeviceLimit(EditText input, Func<float?> limit)
    {
        Color normal = new Color(input.CurrentTextColor);

        void Apply()
        {
            bool exceeds = float.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                && DeviceLimits.Exceeds(value, limit());
            input.SetTextColor(exceeds ? ThemeColors.Warn(input.Context!) : normal);
        }

        input.AddTextChangedListener(new SimpleTextWatcher(Apply));
        Apply();
        return Apply;
    }

    /// <summary>Android просит полный <c>ITextWatcher</c> ради одного нужного колбэка —
    /// <c>EditText.AfterTextChanged</c> (C# event) под капотом требует того же интерфейса, но
    /// оборачивать каждый раз анонимно неудобнее, чем один раз здесь.</summary>
    private sealed class SimpleTextWatcher(Action onChanged) : Java.Lang.Object, ITextWatcher
    {
        public void AfterTextChanged(IEditable? s) => onChanged();
        public void BeforeTextChanged(Java.Lang.ICharSequence? s, int start, int count, int after) { }
        public void OnTextChanged(Java.Lang.ICharSequence? s, int start, int before, int count) { }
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
