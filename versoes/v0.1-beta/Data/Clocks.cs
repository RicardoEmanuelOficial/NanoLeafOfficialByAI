using System.Text.Json.Serialization;

namespace NanoLeaf;

/// <summary>Tipo de um relógio da dock.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClockKind
{
    Timer,
    Alarm,
    Pomodoro,
}

/// <summary>Etapa do pomodoro.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PomodoroPhase
{
    Focus,
    ShortBreak,
    LongBreak,
}

/// <summary>
/// Um relógio da dock: timer (contagem regressiva), alarme (hora do dia) ou pomodoro (foco e pausas).
/// É gravado no state.json do perfil, junto com as abas. Os horários são absolutos (EndsAt, NextRing): um timer
/// que estava correndo continua certo depois de fechar e abrir o app.
/// </summary>
public sealed class DockClock
{
    public const int MaxClocks = 5;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ClockKind Kind { get; set; }
    public string Name { get; set; } = "";

    // Timer
    public int TimerSeconds { get; set; } = 5 * 60;

    // Alarme
    public int AlarmMinutes { get; set; } = 7 * 60;   // minutos desde a meia-noite (7:00)
    public bool AlarmRepeat { get; set; } = true;     // todo dia; desligado = toca uma vez e desliga
    public bool AlarmOn { get; set; }
    public DateTime? NextRing { get; set; }

    // Pomodoro
    public int FocusMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public int LongBreakEvery { get; set; } = 4;      // pausa longa a cada N focos
    public bool AutoContinue { get; set; }            // a próxima etapa começa sozinha
    public PomodoroPhase Phase { get; set; }
    public int FocusDone { get; set; }                // focos concluídos (para saber quando vem a pausa longa)

    // Contagem (timer e pomodoro): correndo = EndsAt; pausado = PausedSeconds; parado = os dois vazios.
    public DateTime? EndsAt { get; set; }
    public int? PausedSeconds { get; set; }

    [JsonIgnore] public bool Running => EndsAt is not null;
    [JsonIgnore] public bool Paused => EndsAt is null && PausedSeconds is not null;

    /// <summary>Precisa do relógio interno rodando (contando ou esperando a hora do alarme).</summary>
    [JsonIgnore] public bool Active => Kind == ClockKind.Alarm ? AlarmOn : Running;

    /// <summary>Duração da etapa atual (timer: a duração escolhida; pomodoro: foco ou pausa), em segundos.</summary>
    [JsonIgnore]
    public int PhaseSeconds => Kind switch
    {
        ClockKind.Timer => TimerSeconds,
        ClockKind.Pomodoro => Phase switch
        {
            PomodoroPhase.ShortBreak => ShortBreakMinutes * 60,
            PomodoroPhase.LongBreak => LongBreakMinutes * 60,
            _ => FocusMinutes * 60,
        },
        _ => 0,
    };

    /// <summary>Segundos que faltam (arredondado para cima, como num cronômetro de cozinha).</summary>
    public int Remaining(DateTime now)
    {
        if (EndsAt is { } end) return Math.Max(0, (int)Math.Ceiling((end - now).TotalSeconds));
        return PausedSeconds ?? PhaseSeconds;
    }

    public void Start(DateTime now)
    {
        if (Kind == ClockKind.Alarm) return;

        var seconds = Remaining(now);
        if (seconds <= 0) seconds = PhaseSeconds;

        EndsAt = now.AddSeconds(seconds);
        PausedSeconds = null;
    }

    public void Pause(DateTime now)
    {
        if (!Running) return;

        PausedSeconds = Math.Max(1, Remaining(now));
        EndsAt = null;
    }

    /// <summary>Volta ao começo (pomodoro: volta para o primeiro foco).</summary>
    public void Reset()
    {
        EndsAt = null;
        PausedSeconds = null;

        if (Kind == ClockKind.Pomodoro)
        {
            Phase = PomodoroPhase.Focus;
            FocusDone = 0;
        }
    }

    /// <summary>Pomodoro: passa para a próxima etapa (parada; quem chama decide se já começa).</summary>
    public void NextPhase()
    {
        EndsAt = null;
        PausedSeconds = null;

        if (Phase == PomodoroPhase.Focus)
        {
            FocusDone++;
            Phase = FocusDone % Math.Max(1, LongBreakEvery) == 0 ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak;
        }
        else
        {
            if (Phase == PomodoroPhase.LongBreak) FocusDone = 0;
            Phase = PomodoroPhase.Focus;
        }
    }

    /// <summary>Alarme: liga e calcula o próximo toque (hoje, se a hora ainda não passou; senão amanhã).</summary>
    public void Arm(DateTime now)
    {
        AlarmOn = true;
        NextRing = NextOccurrence(now);
    }

    public void Disarm()
    {
        AlarmOn = false;
        NextRing = null;
    }

    public DateTime NextOccurrence(DateTime now)
    {
        var today = now.Date.AddMinutes(AlarmMinutes);
        return today > now ? today : today.AddDays(1);
    }

    /// <summary>Corrige valores fora do limite (arquivo editado à mão, por exemplo).</summary>
    public DockClock Sanitized()
    {
        if (string.IsNullOrEmpty(Id)) Id = Guid.NewGuid().ToString("N");
        if (!Enum.IsDefined(Kind)) Kind = ClockKind.Timer;
        if (!Enum.IsDefined(Phase)) Phase = PomodoroPhase.Focus;

        Name = (Name ?? string.Empty).Trim();
        if (Name.Length > 24) Name = Name[..24];

        TimerSeconds = Math.Clamp(TimerSeconds, 1, 24 * 3600 - 1);
        AlarmMinutes = Math.Clamp(AlarmMinutes, 0, 24 * 60 - 1);
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 180);
        ShortBreakMinutes = Math.Clamp(ShortBreakMinutes, 1, 60);
        LongBreakMinutes = Math.Clamp(LongBreakMinutes, 1, 90);
        LongBreakEvery = Math.Clamp(LongBreakEvery, 1, 12);
        FocusDone = Math.Max(0, FocusDone);

        if (PausedSeconds is { } paused) PausedSeconds = Math.Clamp(paused, 1, 24 * 3600);
        if (Kind == ClockKind.Alarm)
        {
            EndsAt = null;
            PausedSeconds = null;
            if (AlarmOn && NextRing is null) AlarmOn = false;
        }

        return this;
    }

    /// <summary>"4:59", "1:04:59".</summary>
    public static string FormatSeconds(int seconds)
    {
        seconds = Math.Max(0, seconds);
        var h = seconds / 3600;
        var m = seconds / 60 % 60;
        var s = seconds % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    /// <summary>"5 min", "1 h 30 min", "45 s".</summary>
    public static string Describe(int seconds)
    {
        var h = seconds / 3600;
        var m = seconds / 60 % 60;
        var s = seconds % 60;

        var parts = new List<string>();
        if (h > 0) parts.Add($"{h} h");
        if (m > 0) parts.Add($"{m} min");
        if (s > 0 || parts.Count == 0) parts.Add($"{s} s");
        return string.Join(" ", parts);
    }
}
