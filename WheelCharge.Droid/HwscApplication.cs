using Android.App;
using Android.Runtime;

namespace WheelCharge.Droid;

/// <summary>
/// Держит <see cref="AppSession"/> — но, в отличие от прежней редакции, не навсегда: владелец
/// 13.08.2026 — «выход значит выход», жест «назад из корня» обязан рвать связь, гасить опрос и
/// уничтожать объект целиком, а не просто «примолкнуть» до следующего показа экрана. Значит
/// <see cref="Session"/> может быть null между таким выходом и следующим запуском корневого
/// экрана — <see cref="EnsureSession"/> заводит взамен уничтоженного новый, а не отдаёт труп со
/// сломанным семафором (ровно та беда, что уже случилась 13.08.2026, когда сессию уничтожали, но
/// не заводили новую на следующем входе).
/// </summary>
/// <remarks>
/// <c>Theme = "@style/AppTheme"</c> — тот же приём, что <c>WheelTalk.Droid/App/MainApplication.cs</c>:
/// без своей темы платформа не знает, что при системном тёмном режиме её текст и фон обязаны
/// смениться вместе, а не порознь (см. комментарий в <c>Resources/values/styles.xml</c>).
/// </remarks>
[Application(Theme = "@style/AppTheme")]
public sealed class HwscApplication : Application
{
    public HwscApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership) { }

    /// <summary>Не-null, пока приложение реально работает. Null — только в зазоре между явным
    /// выходом (<see cref="TeardownSessionOnExplicitExit"/>) и следующим стартом корневого экрана
    /// (<see cref="EnsureSession"/>) — то есть на практике никогда не виден живому экрану, все
    /// они открываются либо самим корнем, либо навигацией из него.</summary>
    public AppSession? Session { get; private set; }

    public override void OnCreate()
    {
        base.OnCreate();
        Session = new AppSession(); // холодный старт процесса — заводим сразу, экрану незачем ждать
    }

    /// <summary>Корневой экран (<c>MainActivity.OnCreate</c>) стартует — если сессии нет (свежий
    /// процесс либо перед этим был явный выход), заводим новую; если есть (поворот, возврат из
    /// фона) — отдаём тот же экземпляр как есть, ничего не перезапуская и не роняя живую связь.</summary>
    public AppSession EnsureSession() => Session ??= new AppSession();

    /// <summary>Явный выход — конец работы (владелец 13.08.2026: «выход значит выход»), не уход в
    /// фон («Домой», звонок, переключение приложений — та вообще сюда не попадает, см.
    /// <c>AppSession.LeaveForeground</c>). Текущая сессия рвёт связь, останавливает опрос и
    /// уничтожается насовсем; следующий запуск корневого экрана заведёт свежую
    /// (<see cref="EnsureSession"/>) — не труп прежней с уничтоженным семафором (ровно так падало
    /// автоподключение 13.08.2026, когда уничтожали, но не заводили новую).</summary>
    public void TeardownSessionOnExplicitExit()
    {
        Session?.Dispose();
        Session = null;
    }
}
