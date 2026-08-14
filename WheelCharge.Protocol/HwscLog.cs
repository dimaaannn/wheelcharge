namespace WheelCharge.Protocol
{
    /// <summary>Направление сырого кадра в логе.</summary>
    public enum HwscLogDirection { Tx, Rx }

    /// <summary>
    /// Дневник сессии — свой минимальный интерфейс, без внешних зависимостей: библиотека не
    /// тащит <c>Microsoft.Extensions.Logging</c>, мост на реальный логгер — дело потребителя.
    /// Два потока речи (docs/LIB-DESIGN.md не разделял их явно, но владелец — да):
    /// <list type="bullet">
    /// <item><see cref="Action"/> — что делает сессия человеческим языком, всегда: "шлю
    /// get_values", "ответ 0x0C, 46 байт", "таймаут 2 c: не дождались …".</item>
    /// <item><see cref="Raw"/> — сырые байты кадра tx/rx, только когда
    /// <see cref="WantsRawFrames"/> перед этим вернул true.</item>
    /// </list>
    /// </summary>
    public interface IHwscLog
    {
        /// <summary>
        /// Нужны ли получателю сырые байты кадров. Сессия смотрит сюда ДО того, как строить
        /// hex-строку — дешёвая проверка перед дорогим форматированием, а не после него: при
        /// выключенных сырых hex не собирается вовсе.
        /// </summary>
        bool WantsRawFrames { get; }

        /// <summary>Действие протокола человеческим языком.</summary>
        void Action(string message);

        /// <summary>
        /// Сырой кадр в hex ("02 06 06"). Сессия зовёт это, только когда
        /// <see cref="WantsRawFrames"/> уже вернул true.
        /// </summary>
        void Raw(HwscLogDirection direction, string hex);
    }

    /// <summary>Молчаливая реализация по умолчанию — чтобы обращения к логу не расползались
    /// проверками на null по всему коду сессии.</summary>
    public sealed class NullHwscLog : IHwscLog
    {
        public static readonly NullHwscLog Instance = new();
        private NullHwscLog() { }

        public bool WantsRawFrames => false;
        public void Action(string message) { }
        public void Raw(HwscLogDirection direction, string hex) { }
    }
}
