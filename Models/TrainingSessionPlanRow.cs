namespace TestGemini.Models;

public sealed class TrainingSessionPlanRow
{
    public DateOnly SessionDate { get; set; }

    public int WeekNumber { get; set; }

    public int SessionNumber { get; set; }

    public int ForceArrows { get; set; }

    public int BalanceArrows { get; set; }

    public int ObjectiveArrows { get; set; }

    public int TotalArrows { get; set; }

    // --- Exercise assignment (by local picker) ---
    public int? StrengthExerciseId { get; set; }
    public string StrengthExercise { get; set; } = string.Empty;   // kept for legacy saved plans

    public int? BalanceExerciseId { get; set; }
    public string BalanceExercise { get; set; } = string.Empty;    // kept for legacy saved plans

    public int? ObjectiveExerciseId { get; set; }
    public string ObjectiveExercise { get; set; } = string.Empty;  // kept for legacy saved plans

    // --- Difficulty score ranges requested by AI ---
    public decimal ForceScoreMin { get; set; }
    public decimal ForceScoreMax { get; set; }

    public decimal BalanceScoreMin { get; set; }
    public decimal BalanceScoreMax { get; set; }

    public decimal GoalScoreMin { get; set; }
    public decimal GoalScoreMax { get; set; }

    // --- Plan metadata ---
    public bool IsDeload { get; set; }

    public string CompetitionMarker { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;
}

