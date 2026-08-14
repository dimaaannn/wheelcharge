using Android.App;
using Android.OS;
using WheelCharge.Ui.Droid.Screens;
using WheelCharge.Ui.Droid.Widgets;
using Android.Content.PM;
using Android.Views;

namespace WheelCharge.Droid;

/// <summary>«Ещё настройки уставок» — рамка вокруг <see cref="MoreSetpointsScreen"/>.</summary>
// AdjustResize не двигает окно под edge-to-edge (план 1.1 §1.1, факт разведки 2) — он здесь ради
// Android 9/10, где AndroidX бэкпортирует инсет IME приближением, а не числом от системы, и просит
// именно этот флаг в манифесте (docs/research-keyboard.md, факт 3).
[Activity(Label = "WheelCharge — ещё настройки", ScreenOrientation = ScreenOrientation.Portrait,
    WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class MoreSetpointsActivity : Activity
{
    private MoreSetpointsScreen _screen = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // Открывается только навигацией из MainActivity — сессия уже обязана существовать.
        var app = ((HwscApplication)Application!).Session
            ?? throw new InvalidOperationException("HwscApplication.Session не создана — экран открыт мимо MainActivity");

        _screen = new MoreSetpointsScreen(this, app.Live);
        SetContentView(_screen.Root);
        EdgeToEdge.Apply(this, _screen.Root); // строго после SetContentView
    }

    protected override void OnStart()
    {
        base.OnStart();
        _screen.Attach();
    }

    protected override void OnStop()
    {
        _screen.Detach();
        base.OnStop();
    }
}
