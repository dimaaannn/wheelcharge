using System.Collections.Generic;
using Android.App;
using Android.Views;
using AndroidX.Core.View;

namespace WheelCharge.Ui.Droid.Widgets;

using Insets = AndroidX.Core.Graphics.Insets;

/// <summary>
/// Приложение во весь экран (владелец 13.08.2026, замечание 1) — приём и часть кода перенесены из
/// <c>WheelTalk.Dashboard.Droid/Screen/EdgeToEdge.cs</c> копией, не ссылкой: HWSC отдельный солюшен,
/// связей на проекты WheelTalk у него нет. Полоса приложения начинается ниже статус-бара/выреза,
/// ничего интерактивного под системными зонами не остаётся, фон под барами — свой (окно уже красит
/// его темой), не отдельная белая полоса. <c>ShortEdges</c> не нужен: содержимое не обязано лезть
/// в вырез, фону хватает того, что даёт <c>SetDecorFitsSystemWindows(false)</c>.
/// <para>
/// ⚠ Порядок вызова важнее вёрстки: звать строго ПОСЛЕ <c>SetContentView</c>. На Android 12+ запрос
/// инсетов до него бьёт NPE — декора ещё нет (тот же капкан уже ловил основной проект в
/// <c>PlaybackActivity</c>, разобран 10.08.2026 — восстановление стека после такого краха его же и
/// зацикливает).
/// </para>
/// </summary>
public static class EdgeToEdge
{
    public static void Apply(Activity activity, View root)
    {
        WindowCompat.SetDecorFitsSystemWindows(activity.Window!, false);

        // Тёмное пространство под шторкой — приёмом WheelTalk (владелец 14.08.2026: «сделай так
        // же»): цвет самого бара НЕ назначается ниоткуда, кроме темы, где он прозрачный. Тёмным
        // это место делает собственный фон приложения, уходящий под бар, — окно тёмное всегда
        // (Resources/values/styles.xml), поэтому значки часов и связи ложатся на тёмное при любой
        // теме телефона.
        //
        // Прежде здесь стояла полупрозрачная чернота через Window.SetStatusBarColor. Работала она
        // ровно до Android 15, где свойство объявлено устаревшим и игнорируется: затемнение просто
        // исчезло бы на новом телефоне, и никто бы не понял почему. Способ WheelTalk этой судьбы
        // лишён — он ничего не просит у системы, а рисует своё.

        // Значки статус-бара — светлые всегда: фон под ними тёмный независимо от темы устройства,
        // и тёмные значки на нём пропадают (тот же довод, что в WheelTalk.Dashboard.Droid).
        if (WindowCompat.GetInsetsController(activity.Window!, root) is { } bars)
            bars.AppearanceLightStatusBars = false;

        int left = root.PaddingLeft, top = root.PaddingTop, right = root.PaddingRight, bottom = root.PaddingBottom;
        ViewCompat.SetOnApplyWindowInsetsListener(root, new Listener(left, top, right, bottom));

        // Плавное следование за клавиатурой (план 1.1 §1.1, путь B4 — владелец 14.08.2026: «штатная
        // механика инсетов, не костыль»). Без колбэка паддинг из Listener приходит только на старте
        // и в конце жеста, и экран режется скачком; WindowInsetsAnimationCompat даёт промежуточные
        // кадры между тем же стартовым и конечным инсетом. DispatchModeStop — раздачу детям не
        // заводим, весь корень уже под одним слушателем (капкан разведки «один рычаг — одному
        // хозяину»). На Android 9/10 система кадров анимации инсетов не шлёт вовсе — там сработает
        // только Listener, и клавиатура придёт одним скачком; это факт платформы этих версий, а не
        // пропущенный путь.
        ViewCompat.SetWindowInsetsAnimationCallback(root, new AnimationCallback(root, left, top, right, bottom));
    }

    private static Insets Mask(WindowInsetsCompat insets) =>
        insets.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout() | WindowInsetsCompat.Type.Ime())!;

    private sealed class Listener(int left, int top, int right, int bottom) : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(View? v, WindowInsetsCompat? insets)
        {
            if (v is null || insets is null) return insets;

            var bars = Mask(insets);
            v.SetPadding(left + bars.Left, top + bars.Top, right + bars.Right, bottom + bars.Bottom);
            return insets;
        }
    }

    private sealed class AnimationCallback(View view, int left, int top, int right, int bottom)
        : WindowInsetsAnimationCompat.Callback(WindowInsetsAnimationCompat.Callback.DispatchModeStop)
    {
        public override WindowInsetsCompat? OnProgress(WindowInsetsCompat? insets, IList<WindowInsetsAnimationCompat>? runningAnimations)
        {
            if (insets is null) return insets;

            var bars = Mask(insets);
            view.SetPadding(left + bars.Left, top + bars.Top, right + bars.Right, bottom + bars.Bottom);
            return insets;
        }
    }
}
