using Android.App;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using WheelCharge.App.Charging;
using WheelCharge.Lab.Droid.Simulation;
using WheelCharge.Ui.Droid.Screens;
using WheelCharge.Ui.Droid.Widgets;
using Android.Content.PM;

namespace WheelCharge.Lab.Droid;

/// <summary>
/// Весь стенд — один экран: полоса ручек сверху, показываемый экран приложения снизу. Экраны здесь
/// те же самые классы, что в бою (<c>WheelCharge.Ui.Droid.Screens</c>), а не их подобие: стенд, в
/// котором вёрстка своя, врёт ровно там, где на него положились.
/// </summary>
// AdjustResize — то же, что и у боевого MoreSetpointsActivity (план 1.1 §1.1): стенд обязан вести
// себя как бой на Android 9/10, иначе он ровно там, где нужнее всего, соврёт.
[Activity(Label = "WheelCharge Lab", MainLauncher = true, ScreenOrientation = ScreenOrientation.Portrait,
    WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class LabActivity : Activity
{
    private static readonly string[] ScreenNames = ["Главный", "График во весь экран", "Ещё настройки", "Показания", "Лог", "Поиск прибора"];
    private static readonly string[] StageNames = ["начало CC", "середина CC", "дозаряд CV", "готово"];
    private static readonly ChargeStage[] Stages = [ChargeStage.CcStart, ChargeStage.CcMiddle, ChargeStage.CvTopping, ChargeStage.Done];

    /// <summary>Ширины, на которых верстка обязана оставаться ровной (владелец 13.08.2026,
    /// замечание 2 — плитки и отступы). 0 — «как есть», во весь экран телефона.</summary>
    private static readonly string[] WidthNames = ["как есть", "320 dp", "360 dp", "393 dp", "600 dp"];
    private static readonly int[] Widths = [0, 320, 360, 393, 600];

    private LabSession _session = null!;
    private LinearLayout _chrome = null!;
    private FrameLayout _stage = null!;
    private Button _linkButton = null!;
    private Spinner _screenPicker = null!;

    private MountedScreen? _current;
    private int _screenIndex;
    private int _widthDp;
    private bool _started;

    /// <summary>Стендовый двойник <c>PasswordStore.stopped_by_user</c> — прибор на стенде один и
    /// известен всегда, а этот флаг демонстрирует ту же развилку кнопки связи, что и в бою (план
    /// 1.1 §1.3): ставит «Отключиться» из меню, снимает выбор устройства в выдуманном поиске.</summary>
    private bool _stoppedByUser;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _session = ((LabApplication)Application!).Session;
        LabPresets.SeedIfEmpty(this);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.AddView(BuildChrome());

        _stage = new FrameLayout(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f),
        };
        root.AddView(_stage);

        SetContentView(root);
        EdgeToEdge.Apply(this, root); // строго после SetContentView — тот же порядок, что в бою

        ShowScreen(0);
    }

    protected override void OnStart()
    {
        base.OnStart();
        _started = true;
        _current?.Attach();
        RefreshLinkButton();
    }

    protected override void OnStop()
    {
        _current?.Detach();
        _started = false;
        base.OnStop();
    }

    /// <summary>Полоса ручек спрятана — «назад» возвращает её, а не выходит из стенда: снимок
    /// делается без хрома, и выходить из этого состояния переустановкой не годится.
    /// <para>Через <see cref="OnKeyDown"/>, а не <c>OnBackPressed</c>: тот с Android 13 объявлен
    /// устаревшим, а тащить ради одной кнопки диспетчер из AndroidX дороже пользы.</para></summary>
    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode != Keycode.Back) return base.OnKeyDown(keyCode, e);

        if (_chrome.Visibility == ViewStates.Gone)
        {
            _chrome.Visibility = ViewStates.Visible;
            return true;
        }

        // Экраны стенда меняются внутри одной активности, стека у них нет — и «назад» с любого
        // из них сворачивал стенд вместо возврата на главный (найдено владельцем 14.08.2026).
        // В боевом приложении этой беды нет: там каждый экран — своя активность, и стек ведёт
        // система. Здесь роль стека играет одна строка: не на главном — вернуться на главный.
        if (_screenIndex != 0)
        {
            ShowScreen(0);
            return true;
        }

        return base.OnKeyDown(keyCode, e);
    }

    // ------------------------------------------------------------- полоса ручек

    private View BuildChrome()
    {
        _chrome = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _chrome.SetBackgroundColor(Color.Rgb(0x1B, 0x1C, 0x20));
        int pad = (int)ViewFactory.Dp(this, 6);
        _chrome.SetPadding(pad, pad, pad, pad);

        var top = ViewFactory.HorizontalLayout(this);
        _screenPicker = Picker(ScreenNames, 0, ShowScreen);
        top.AddView(_screenPicker, Weighted());
        top.AddView(Picker(StageNames, 0, i => _session.Charger.Run.SetStage(Stages[i])), Weighted());
        _chrome.AddView(top);

        var bottom = ViewFactory.HorizontalLayout(this);
        bottom.AddView(Picker(WidthNames, 0, SetWidth), Weighted());

        _linkButton = ViewFactory.ActionButton(this, "");
        _linkButton.Click += (_, _) =>
        {
            if (_session.IsConnected) _session.Drop();
            else _session.Connect();
            RefreshLinkButton();
        };
        bottom.AddView(_linkButton);

        var hide = ViewFactory.ActionButton(this, "⛶");
        hide.Click += (_, _) => _chrome.Visibility = ViewStates.Gone;
        bottom.AddView(hide);

        _chrome.AddView(bottom);
        return _chrome;
    }

    private static LinearLayout.LayoutParams Weighted() =>
        new(0, ViewGroup.LayoutParams.WrapContent, 1f);

    private Spinner Picker(string[] items, int selected, Action<int> onPick)
    {
        var spinner = new Spinner(this);
        var adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleSpinnerItem, items);
        adapter.SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
        spinner.Adapter = adapter;
        spinner.SetSelection(selected);
        spinner.ItemSelected += (_, e) => onPick(e.Position);
        return spinner;
    }

    private void RefreshLinkButton() =>
        _linkButton.Text = _session.IsConnected ? "● связь есть" : "○ связь потеряна";

    // ------------------------------------------------------------- показ экрана

    private void SetWidth(int index)
    {
        _widthDp = Widths[index];
        if (_current is { } mounted) ApplyWidth(mounted.Root);
    }

    private void ApplyWidth(View screenRoot)
    {
        int width = _widthDp == 0
            ? ViewGroup.LayoutParams.MatchParent
            : (int)ViewFactory.Dp(this, _widthDp);
        screenRoot.LayoutParameters = new FrameLayout.LayoutParams(width, ViewGroup.LayoutParams.MatchParent, GravityFlags.CenterHorizontal);
        screenRoot.RequestLayout();
    }

    private void ShowScreen(int index)
    {
        if (_current is not null && index == _screenIndex) return;
        _screenIndex = index;

        if (_current is { } previous)
        {
            if (_started) previous.Detach();
            _stage.RemoveAllViews();
        }

        var mounted = Build(index);
        _current = mounted;
        _stage.AddView(mounted.Root);
        ApplyWidth(mounted.Root);
        if (_started) mounted.Attach();

        // Экран мог смениться не пикером, а тапом внутри самого экрана (плитка → график,
        // «Ещё уставки»): пикер обязан показывать, что открыто на самом деле.
        _screenPicker.SetSelection(index);
    }

    private MountedScreen Build(int index)
    {
        switch (index)
        {
            case 1:
            {
                var screen = new ChartScreen(this, _session.Live);
                return new MountedScreen(screen.Root, screen.Attach, screen.Detach);
            }
            case 2:
            {
                var screen = new MoreSetpointsScreen(this, _session.Live);
                return new MountedScreen(screen.Root, screen.Attach, screen.Detach);
            }
            case 3:
            {
                var screen = new ReadingsScreen(this, _session.Live);
                return new MountedScreen(screen.Root, screen.Attach, screen.Detach);
            }
            case 4:
            {
                var screen = new LogScreen(this, _session.Live);
                return new MountedScreen(screen.Root, screen.Attach, screen.Detach);
            }
            case 5:
            {
                var root = BuildFakeScan();
                return new MountedScreen(root, () => { }, () => { });
            }
            default:
            {
                var screen = new MainScreen(this, _session.Live, new LabScreenHost(this));
                return new MountedScreen(screen.Root, screen.Attach, screen.Detach);
            }
        }
    }

    /// <summary>
    /// Выдуманный поиск прибора: ровно одно устройство в списке — то же, которым притворяется
    /// стенд. Настоящего скана здесь нет и быть не может (BLE у стенда нет вовсе, ни строки
    /// разрешений в манифесте), а показать сам путь «поиск → выбор → связь» надо.
    /// </summary>
    private View BuildFakeScan()
    {
        var column = ViewFactory.VerticalLayout(this);

        var title = ViewFactory.Label(this, "Поиск прибора", 18);
        title.SetTypeface(title.Typeface, TypefaceStyle.Bold);
        column.AddView(title);

        var hint = ViewFactory.Label(this, "поиск…", 12);
        hint.SetTextColor(ThemeColors.Muted(this));
        column.AddView(hint);

        var device = ViewFactory.ChipButton(this, LabSession.DeviceName + "\n" + LabSession.DeviceAddress);
        device.SetLines(2);
        device.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, (int)ViewFactory.Dp(this, 58));
        device.Click += (_, _) =>
        {
            // Выбор устройства в поиске — тот же жест, что ConnectionActivity.SaveDevice в бою:
            // снимает «отключено пользователем» (план 1.1 §1.3, шаг 6 — «выбор прибора в поиске
            // снимает флаг»).
            _stoppedByUser = false;
            _session.Connect();
            RefreshLinkButton();
            ShowScreen(0);
        };
        column.AddView(device);

        var note = ViewFactory.Label(this, "стенд показывает одно устройство — своё; настоящего скана здесь нет", 11);
        note.SetTextColor(ThemeColors.Muted(this));
        column.AddView(note);

        return column;
    }

    /// <summary>Показанный экран, приведённый к общему виду: у экранов нет общего предка (и не
    /// надо — общего у них ровно эти три вещи), а полосе ручек нужен один способ их вешать и
    /// снимать.</summary>
    private sealed record MountedScreen(View Root, Action Attach, Action Detach);

    /// <summary>Стендовая сторона <see cref="IScreenHost"/>: соседний экран — не другая
    /// <c>Activity</c>, а другой пункт того же пикера; «Отключиться» рвёт выдуманную связь.</summary>
    private sealed class LabScreenHost(LabActivity lab) : IScreenHost
    {
        public void OpenChart() => lab.ShowScreen(1);
        public void OpenMoreSetpoints() => lab.ShowScreen(2);
        public void OpenReadings() => lab.ShowScreen(3);
        public void OpenLog() => lab.ShowScreen(4);

        // Не мгновенная связь по нажатию, а тот же путь, каким идёт человек у прибора: экран
        // поиска с одним найденным устройством (владелец 14.08.2026). Демонстрация обязана
        // показывать весь путь, иначе на стенде не видно ни экрана поиска, ни того, что связь
        // берётся не из воздуха.
        public void OpenConnection() => lab.ShowScreen(5);

        // Прибор на стенде известен всегда (он один и выдуманный) — развилка кнопки зависит
        // только от «ушли сами», как и в бою (ReconnectPolicy.ForButton, план 1.1 §1.3).
        public ReconnectAction ReconnectAction => ReconnectPolicy.ForButton(hasSavedDevice: true, lab._stoppedByUser);

        /// <summary>Возврат к тому же прибору — на стенде это просто «связь снова есть»: искать
        /// нечего, прибор один и тот же (владелец 14.08.2026). Отключались сами — тот же путь, что
        /// и без сохранённого прибора: поиск, не мгновенная связь.</summary>
        public void Reconnect()
        {
            if (ReconnectAction == ReconnectAction.Search) { lab.ShowScreen(5); return; }
            lab._session.Connect();
            lab.RefreshLinkButton();
        }

        public void Disconnect()
        {
            lab._stoppedByUser = true;
            lab._session.Drop();
            lab.RefreshLinkButton();
        }
    }
}
