using Android.App;
using Android.Runtime;

namespace WheelCharge.Lab.Droid;

/// <summary>Держит выдуманный прогон между пересозданиями экрана (поворот, смена ширины) — как
/// боевое приложение держит связь. Тема — та же <c>@style/AppTheme</c> из библиотеки экранов:
/// стенд обязан выглядеть ровно как бой, включая светлый/тёмный режим.</summary>
[Application(Theme = "@style/AppTheme", Label = "WheelCharge Lab")]
public sealed class LabApplication : Application
{
    public LabApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership) { }

    public LabSession Session { get; private set; } = null!;

    public override void OnCreate()
    {
        base.OnCreate();
        Session = new LabSession();
    }
}
