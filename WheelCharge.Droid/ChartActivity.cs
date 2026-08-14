using Android.App;
using Android.OS;
using WheelCharge.Ui.Droid.Screens;
using WheelCharge.Ui.Droid.Widgets;
using Android.Content.PM;

namespace WheelCharge.Droid;

/// <summary>Полноэкранный график — рамка вокруг <see cref="ChartScreen"/>.
/// <para>Ландшафт разрешён и не блокируется атрибутом — так график шире и читается легче.</para></summary>
[Activity(Label = "WheelCharge — график", ScreenOrientation = ScreenOrientation.Portrait)]
public sealed class ChartActivity : Activity
{
    private ChartScreen _screen = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // Открывается только с главного экрана — сессия уже обязана существовать.
        var app = ((HwscApplication)Application!).Session
            ?? throw new InvalidOperationException("HwscApplication.Session не создана — экран открыт мимо MainActivity");

        _screen = new ChartScreen(this, app.Live);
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
