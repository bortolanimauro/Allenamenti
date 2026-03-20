namespace TestGemini.Data;

public sealed class ExerciseCategory
{
    public int Id { get; set; }
    public string Slug { get; set; } = "";       // e.g. FORZA, EQUILIBRIO
    public string Name { get; set; } = "";       // e.g. "Forza e Potenza"
    public int SortOrder { get; set; }

    public ICollection<Exercise> Exercises { get; set; } = [];
}
