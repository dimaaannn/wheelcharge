using System.Collections.Generic;
using System.Linq;

namespace WheelCharge.App.Charging
{
    /// <summary>
    /// Шаблон колеса: имя модели и напряжение полного заряда. Всё, что зарядникy нужно знать
    /// о чужом колесе, — до какого напряжения его заряжают.
    /// </summary>
    /// <param name="Brand">Марка, как её пишут на колесе.</param>
    /// <param name="Model">Модель.</param>
    /// <param name="FullVolts">
    /// Напряжение полного заряда, <c>S × 4,2</c>. <b>Это потолок, а не рекомендация:</b> заряжать
    /// до него каждый раз колесу вредно, и человек уставку правит руками — шаблон только избавляет
    /// от поиска числа в интернете.
    /// </param>
    /// <param name="Series">Ряд банок.</param>
    /// <param name="WattHours">Паспортная ёмкость. <c>null</c> — источник её не назвал.</param>
    public sealed record WheelTemplate(string Brand, string Model, float FullVolts, int Series, int? WattHours)
    {
        /// <summary>Строка для выпадающего списка: марка, модель и напряжение с рядом.</summary>
        public string DisplayName => $"{Brand} {Model} · {FullVolts:0.#} В ({Series}S)";
    }

    /// <summary>
    /// Каталог колёс для выбора шаблоном (<c>docs/WHEEL-PACKS.md</c> рядом — там же происхождение
    /// каждого числа и ловушки данных). Копия, не ссылка: связывать солюшены ради таблицы
    /// владелец не велел.
    /// <para>
    /// <b>Ток шаблон не подставляет и подставлять не может.</b> Ток заряда — свойство зарядника
    /// и привычки хозяина, а не колеса: одно и то же колесо заряжают и полутора амперами на ночь,
    /// и пятью в дороге. Шаблон даёт напряжение, ток человек ставит сам.
    /// </para>
    /// </summary>
    public static class WheelTemplates
    {
        public static readonly IReadOnlyList<WheelTemplate> All =
        [
            // Begode / Gotway
            new("Begode", "A2", 84f, 20, 750),
            new("Begode", "C8", 84f, 20, 1500),
            new("Begode", "Mten3 (460 Вт·ч)", 84f, 20, 460),
            new("Begode", "Mten3 (512 Вт·ч)", 84f, 20, 512),
            new("Begode", "MSX 84 (1600 Вт·ч)", 84f, 20, 1600),
            new("Begode", "MSX 84 (1859 Вт·ч)", 84f, 20, 1859),
            new("Begode", "Nikola 84", 84f, 20, 1600),
            new("Begode", "Falcon", 100.8f, 24, 900),
            new("Begode", "Falcon Pro", 100.8f, 24, 1800),
            new("Begode", "Nikola+", 100.8f, 24, 1451),
            new("Begode", "Hero", 100.8f, 24, 1440),
            new("Begode", "T4", 100.8f, 24, 1800),
            new("Begode", "MSP", 100.8f, 24, null),
            new("Begode", "RS", 100.8f, 24, null),
            new("Begode", "Monster Pro", 100.8f, 24, null),
            new("Begode", "Master", 134.4f, 32, 2400),
            new("Begode", "Master Pro (V2)", 134.4f, 32, 4800),
            new("Begode", "EX30", 134.4f, 32, 3600),
            new("Begode", "Extreme", 134.4f, 32, 2400),
            new("Begode", "Blitz", 134.4f, 32, 2400),
            new("Begode", "X-Way 134", 134.4f, 32, 2400),
            new("Begode", "Blitz Pro", 168f, 40, 3000),
            new("Begode", "X-Way 168", 168f, 40, 3000),
            new("Begode", "ET Max", 168f, 40, 3000),
            new("Begode", "Panther", 168f, 40, 4400),
            new("Begode", "Race", 210f, 50, 3800),
            new("Begode", "X-Max", 252f, 60, 4400),

            // Veteran / Leaperkim
            new("Veteran", "Sherman", 100.8f, 24, 3200),
            new("Veteran", "Sherman Max", 100.8f, 24, 3600),
            new("Veteran", "Sherman S", 100.8f, 24, 3600),
            new("Veteran", "Patton", 126f, 30, 2220),
            new("Veteran", "Patton-S", 126f, 30, 2220),
            new("Veteran", "Sherman L", 151.2f, 36, 4000),
            new("Veteran", "Lynx", 151.2f, 36, 2700),
            new("Veteran", "Lynx-S", 151.2f, 36, 2700),
            new("Veteran", "Oryx", 176.4f, 42, 4700),

            // KingSong
            new("KingSong", "KS-16X", 84f, 20, 1554),
            new("KingSong", "KS-S18", 84f, 20, 903),
            new("KingSong", "KS-S19", 100.8f, 24, 1110),
            new("KingSong", "KS-S19 Pro", 100.8f, 24, 1800),
            new("KingSong", "KS-S20", 126f, 30, 2200),
            new("KingSong", "KS-S22 / S22 Pro", 126f, 30, 2220),
            new("KingSong", "KS-S22 Eagle", 126f, 30, 2220),
            new("KingSong", "KS-F18", 151.2f, 36, 2700),
            new("KingSong", "KS-F22 Pro", 176.4f, 42, 3108),

            // InMotion
            new("InMotion", "V11", 84f, 20, null),
            new("InMotion", "V12", 100.8f, 24, null),
            new("InMotion", "V12S", 100.8f, 24, null),
            new("InMotion", "V13 Challenger (2220 Вт·ч)", 126f, 30, 2220),
            new("InMotion", "V13 Challenger (3024 Вт·ч)", 126f, 30, 3024),
            new("InMotion", "V14 Adventure", 134.4f, 32, 2400),
            new("InMotion", "P6", 235.2f, 56, 4200),
        ];

        /// <summary>Имя, которым шаблон подписывает набор: марка и модель, без напряжения —
        /// напряжение и так стоит в самой строке набора.</summary>
        public static string PresetName(WheelTemplate template) => $"{template.Brand} {template.Model}";

        /// <summary>Строки для выпадающего списка в порядке каталога (по марке, внутри — по росту
        /// напряжения).</summary>
        public static IReadOnlyList<string> DisplayNames() => [.. All.Select(t => t.DisplayName)];
    }
}
