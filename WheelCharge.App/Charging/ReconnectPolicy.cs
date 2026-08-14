namespace WheelCharge.App.Charging
{
    /// <summary>Что показывает кнопка связи и что делает клик по ней.</summary>
    public enum ReconnectAction
    {
        /// <summary>Прибор уже выбирали и человек не отключался сам — клик ведёт назад к нему же,
        /// без поиска.</summary>
        Reconnect,

        /// <summary>Прибора ещё не выбирали либо человек сам нажал «Отключиться» — клик ведёт в
        /// поиск устройств.</summary>
        Search,
    }

    /// <summary>
    /// Одно место, где решают, стоит ли гнаться за связью. Решение было размазано по трём местам —
    /// <c>MainActivity.OnStart</c> (автоподключение, один раз за жизнь активности), кнопке
    /// «Подключиться заново» (свой путь) и флагу <c>PasswordStore.stopped_by_user</c> (третий); ни
    /// одно не знало про два других, и поведение зависело от того, каким путём человек пришёл
    /// (жалоба владельца 14.08.2026: «иногда переподключение не происходит, иногда кидает на
    /// страницу поиска»). Экраны и активность только спрашивают эту функцию, сами не решают.
    /// </summary>
    public static class ReconnectPolicy
    {
        /// <summary>
        /// Стоит ли пытаться связаться самим, пока экран виден — не по клику человека (для клика
        /// действие определяет <see cref="ForButton"/>, оно не обусловлено текущей связью).
        /// </summary>
        /// <param name="hasSavedDevice">Прибор когда-то выбирали — есть адрес и пароль.</param>
        /// <param name="stoppedByUser">Человек сам нажал «Отключиться» и с тех пор не выбирал
        /// прибор заново.</param>
        /// <param name="isConnected">Связь есть прямо сейчас — гнаться некуда.</param>
        public static bool ShouldChase(bool hasSavedDevice, bool stoppedByUser, bool isConnected) =>
            hasSavedDevice && !stoppedByUser && !isConnected;

        /// <summary>
        /// Что делает кнопка связи. «Ушли сами» и «прибора нет» ведут в один и тот же поиск —
        /// разница между ними не в действии кнопки, а в том, что показывает экран до клика.
        /// </summary>
        public static ReconnectAction ForButton(bool hasSavedDevice, bool stoppedByUser) =>
            hasSavedDevice && !stoppedByUser ? ReconnectAction.Reconnect : ReconnectAction.Search;
    }
}
