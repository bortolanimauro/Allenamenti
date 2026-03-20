namespace TestGemini.Models;

public sealed class TrainingProgramRequest
{
    public BowType BowType { get; set; } = BowType.Olympic;

    public DateOnly StartDate { get; set; }

    public DateOnly EndDate { get; set; }

    public int SessionsPerWeek { get; set; }

    public int StartArrows { get; set; }

    public int EndArrows { get; set; }

    public int MesoCycles { get; set; } = 3;

    public int MicroCyclesPerMeso { get; set; } = 4;

    public ArrowDistributionMode DistributionMode { get; set; } = ArrowDistributionMode.PhasePercentages;

    public int FixedForcePercentage { get; set; } = 30;

    public int FixedBalancePercentage { get; set; } = 30;

    public int FixedObjectivePercentage { get; set; } = 40;

    public int InitialPhaseForcePercentage { get; set; } = 40;

    public int InitialPhaseBalancePercentage { get; set; } = 30;

    public int InitialPhaseObjectivePercentage { get; set; } = 30;

    public int CentralPhaseForcePercentage { get; set; } = 30;

    public int CentralPhaseBalancePercentage { get; set; } = 25;

    public int CentralPhaseObjectivePercentage { get; set; } = 45;

    public int FinalPhaseForcePercentage { get; set; } = 15;

    public int FinalPhaseBalancePercentage { get; set; } = 25;

    public int FinalPhaseObjectivePercentage { get; set; } = 60;

    public string PromptOverride { get; set; } = string.Empty;

    public IReadOnlyList<DateOnly> CompetitionDates { get; set; } = [];
}
