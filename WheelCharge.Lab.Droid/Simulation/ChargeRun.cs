namespace WheelCharge.Lab.Droid.Simulation;

/// <summary>Стадия зарядки — то, что на приборе ждать минутами, а то и часами. Переключателем на
/// стенде она берётся сразу.</summary>
public enum ChargeStage
{
    /// <summary>Начало CC: ток на уставке, напряжение внизу, заряд единицы процентов.</summary>
    CcStart,

    /// <summary>Середина CC: ток всё ещё на уставке, напряжение подросло.</summary>
    CcMiddle,

    /// <summary>Добивание CV: напряжение упёрлось в уставку, ток падает — самая долгая часть
    /// настоящей зарядки и самая редко виденная глазами.</summary>
    CvTopping,

    /// <summary>Готово: ток у самого дна, оценка около сотни.</summary>
    Done,
}

/// <summary>
/// Выдуманная зарядка: одно число состояния (доля заряда) и физика вокруг него. Числа отсюда идут
/// тем же путём, что живые, — через <see cref="WheelCharge.Protocol.HwscValues"/> и настоящий
/// <c>ChargeEstimator</c>, — поэтому важно, чтобы они были не «какие-нибудь», а правдоподобные:
/// оценка заряда дисконтирует напряжение током, и на выдумке «ток всегда 5 А» она вела бы себя не
/// так, как на приборе.
/// </summary>
/// <remarks>
/// <para>
/// Две фазы Li-ion: пока ток держится на уставке, растёт напряжение (CC); когда напряжение упёрлось
/// в уставку — падает ток (CV). Плюс капкан, ради которого в оценке и нужен ток: <b>под током
/// измеренное напряжение завышено</b> на падении внутреннего сопротивления пака. Здесь это
/// смоделировано явно (<see cref="InternalOhms"/>) — иначе стенд показывал бы оценку добрее, чем
/// прибор.
/// </para>
/// <para>
/// Времени своего не держит: доля заряда считается от часов при каждом чтении. Ни таймера, ни
/// потока — тикает тот же цикл опроса, что и в бою.
/// </para>
/// </remarks>
public sealed class ChargeRun
{
    /// <summary>За столько реального времени прогон проходит от пустого до полного. Настоящая
    /// зарядка идёт часами — ждать их на стенде не за чем.</summary>
    private static readonly TimeSpan FullRun = TimeSpan.FromMinutes(3);

    /// <summary>Доля заряда, на которой ток сходит с уставки и начинается CV.</summary>
    private const float CcEnd = 0.72f;

    /// <summary>Крутизна спада тока в CV: на сколько долей заряда ток падает в e раз.</summary>
    private const float TaperScale = 0.09f;

    /// <summary>Внутреннее сопротивление пака, Ом — оно и завышает измеренное напряжение под током.</summary>
    private const float InternalOhms = 0.35f;

    /// <summary>Паспортная ёмкость выдуманного пака, Ач — только для плитки «Залито».</summary>
    private const float PackAmpHours = 30f;

    private float _chargeAtMark;
    private DateTimeOffset _mark = DateTimeOffset.UtcNow;
    private bool _running = true;

    public ChargeRun(ChargeStage stage = ChargeStage.CcStart) => Stage = stage;

    public ChargeStage Stage { get; private set; }

    /// <summary>Прыжок на стадию: доля заряда встаёт в её начало и прогон продолжается оттуда сам.</summary>
    public void SetStage(ChargeStage stage)
    {
        Stage = stage;
        Mark(stage switch
        {
            ChargeStage.CcStart => 0.04f,
            ChargeStage.CcMiddle => 0.45f,
            ChargeStage.CvTopping => 0.88f,
            _ => 1f,
        });
    }

    /// <summary>Выход разомкнут — заряд стоит, ток ноль, напряжение падает до напряжения покоя.
    /// Ровно то, что видно на приборе после «Отключить питание».</summary>
    public bool Running
    {
        get => _running;
        set
        {
            if (_running == value) return;
            Mark(ChargeFraction);   // сперва зафиксировать, где остановились
            _running = value;
        }
    }

    private void Mark(float charge)
    {
        _chargeAtMark = Math.Clamp(charge, 0f, 1f);
        _mark = DateTimeOffset.UtcNow;
    }

    /// <summary>Доля заряда пака, 0…1 — единственное состояние прогона.</summary>
    public float ChargeFraction
    {
        get
        {
            if (!_running) return _chargeAtMark;
            float grown = (float)((DateTimeOffset.UtcNow - _mark).TotalSeconds / FullRun.TotalSeconds);
            return Math.Clamp(_chargeAtMark + grown, 0f, 1f);
        }
    }

    /// <summary>Мгновенные показания пака при заданных уставках прибора.</summary>
    /// <param name="setpointVolts">Уставка напряжения — она же «полный пак» (правило владельца).</param>
    /// <param name="setpointAmps">Уставка тока — потолок фазы CC.</param>
    public PackReading Read(float setpointVolts, float setpointAmps)
    {
        float charge = ChargeFraction;
        int cells = Math.Max(1, (int)MathF.Round(setpointVolts / 4.2f));
        float packMin = cells * 2.8f;
        float span = MathF.Max(1f, setpointVolts - packMin);

        // Вогнутая кривая: основной подъём напряжения — в начале, дальше асимптота к уставке.
        float restVolts = packMin + span * MathF.Pow(charge, 0.45f);

        float amps = !_running ? 0f
            : charge < CcEnd ? setpointAmps
            : setpointAmps * MathF.Exp(-(charge - CcEnd) / TaperScale);

        float volts = MathF.Min(setpointVolts, restVolts + amps * InternalOhms);

        return new PackReading(
            Volts: volts,
            Amps: amps,
            ChargedAmpHours: charge * PackAmpHours,
            ChargedWattHours: charge * PackAmpHours * (packMin + setpointVolts) / 2f,
            LoadFraction: setpointAmps <= 0 ? 0f : amps / setpointAmps);
    }
}

/// <summary>Что «меряет» выдуманный пак в этот миг.</summary>
/// <param name="LoadFraction">Доля от уставки тока — ею греется корпус и считается «управление током».</param>
public readonly record struct PackReading(float Volts, float Amps, float ChargedAmpHours, float ChargedWattHours, float LoadFraction);
