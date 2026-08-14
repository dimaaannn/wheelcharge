using System.Threading;
using System.Threading.Tasks;

namespace WheelCharge.Protocol
{
    /// <summary>
    /// Служебный API (docs/API-SPLIT.md, владелец 13.08.2026) — вся уставочная кухня прибора:
    /// калибровки, пределы, свойства железа. Читать и писать позволяет любое поле каталога
    /// <see cref="ConfigFields"/> — общего или служебного уровня без разбора: запрет — дело
    /// приложения, не библиотеки. Достаётся только через <see cref="Charger.Service"/>, а
    /// не напрямую: слово <c>Service</c> в каждом вызове — предупреждение самим своим видом.
    /// </summary>
    public sealed class ChargerService
    {
        private readonly HwscSession _session;

        internal ChargerService(HwscSession session) => _session = session;

        /// <summary>Прочитать текущие настройки — то же чтение, что и в общем API; значение
        /// конкретного поля достаётся через <see cref="ConfigField.ReadFrom"/>.</summary>
        public Task<HwscConfig> ReadConfigAsync(CancellationToken ct) => _session.ReadConfigAsync(ct);

        /// <summary>Записать любое числовое поле каталога.</summary>
        public Task<WriteResult> SetAsync(ConfigField field, float value, CancellationToken ct) =>
            _session.WriteAsync(field, value, ct);

        /// <summary>Записать любое строковое поле каталога (имя BLE, язык экрана).</summary>
        public Task<WriteResult> SetAsync(ConfigField field, string value, CancellationToken ct) =>
            _session.WriteAsync(field, value, ct);
    }
}
