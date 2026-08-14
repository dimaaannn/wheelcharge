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

        // Клавиатура и её плавность — один хозяин на оба рычага (план 1.1 §1.1, пути B3+B4; владелец
        // 14.08.2026: «штатная механика инсетов, не костыль»). Почему именно один объект, а не
        // слушатель и колбэк порознь: система шлёт обычные инсеты УЖЕ КОНЕЧНЫМИ в самом начале жеста,
        // а кадры анимации идут после —два независимых обработчика дали бы скачок в конечное
        // положение, откат к начальному и лишь затем плавный ход. Поэтому пока анимация идёт,
        // слушатель клавиатуру не считает (её ведёт OnProgress), а по концу пересчитывает всё разом.
        var keyboard = new InsetsHost(root, left, top, right, bottom);
        ViewCompat.SetOnApplyWindowInsetsListener(root, keyboard);

        // DispatchModeStop — раздачу кадров детям не заводим, весь корень уже под одним хозяином.
        // На Android 9/10 система кадров анимации инсетов не шлёт вовсе: там сработает только
        // слушатель, и клавиатура придёт одним скачком. Это факт тех платформ, а не пропущенный путь.
        ViewCompat.SetWindowInsetsAnimationCallback(root, keyboard);
    }

    private static int Bars => WindowInsetsCompat.Type.SystemBars();

    /// <summary>
    /// Хозяин инсетов корня: и обычных, и тех, что приходят кадрами во время анимации клавиатуры.
    /// </summary>
    private sealed class InsetsHost(View view, int left, int top, int right, int bottom)
        : WindowInsetsAnimationCompat.Callback(DispatchModeStop), IOnApplyWindowInsetsListener
    {
        /// <summary>Клавиатура сейчас едет — её высоту ведёт <see cref="OnProgress"/>, не слушатель.</summary>
        private bool _animating;

        public WindowInsetsCompat? OnApplyWindowInsets(View? v, WindowInsetsCompat? insets)
        {
            if (insets is not null) Apply(insets, withIme: !_animating);
            return insets;
        }

        public override void OnPrepare(WindowInsetsAnimationCompat? animation) => _animating = true;

        public override WindowInsetsCompat? OnProgress(WindowInsetsCompat? insets, IList<WindowInsetsAnimationCompat>? runningAnimations)
        {
            if (insets is not null) Apply(insets, withIme: true);
            return insets;
        }

        public override void OnEnd(WindowInsetsAnimationCompat? animation)
        {
            _animating = false;
            // Последний кадр анимации не обязан совпасть с конечным состоянием окна, а новых
            // обычных инсетов после конца жеста никто не пришлёт — просим их сами.
            view.RequestApplyInsets();
        }

        private void Apply(WindowInsetsCompat insets, bool withIme)
        {
            int mask = Bars | WindowInsetsCompat.Type.DisplayCutout();
            if (withIme) mask |= WindowInsetsCompat.Type.Ime();

            var pad = insets.GetInsets(mask)!;
            view.SetPadding(left + pad.Left, top + pad.Top, right + pad.Right, pad.Bottom + bottom);
        }
    }
}
