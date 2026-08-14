using Android.App;
using Android.OS;
using WheelCharge.Ui.Droid.Screens;
using WheelCharge.Ui.Droid.Widgets;
using Android.Content.PM;

namespace WheelCharge.Droid;

/// <summary>«Ещё настройки уставок» — рамка вокруг <see cref="MoreSetpointsScreen"/>.</summary>
[Activity(Label = "WheelCharge — ещё настройки", ScreenOrientation = ScreenOrientation.Portrait)]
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
