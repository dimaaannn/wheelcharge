namespace WheelCharge.Ui.Droid.Screens;

/// <summary>
/// Куда экран уходит и как рвёт связь — второе (после <see cref="IChargerDevice"/>) и последнее,
/// что он знает о мире. Бой открывает соседние <c>Activity</c> и рвёт BLE; стенд переключает
/// свою страницу и гасит выдумку. Сам экран разницы не видит и видеть не должен.
/// </summary>
public interface IScreenHost
{
    /// <summary>Тап по любой плитке телеметрии — полноэкранный график (владелец 13.08.2026).</summary>
    void OpenChart();

    void OpenMoreSetpoints();
    void OpenReadings();
    void OpenLog();

    /// <summary>«Подключиться» с приглашения либо «Подключиться заново» после обрыва.</summary>
    void OpenConnection();

    /// <summary>«Отключиться» из меню «⋮» — уход по своей воле, не обрыв.</summary>
    void Disconnect();
}
