using TestGemini.Data;

namespace TestGemini.Services;

public interface IExerciseService
{
    Task<List<ExerciseCategory>> GetCategoriesAsync();
    Task<ExerciseCategory> CreateCategoryAsync(string categoryName);
    Task<Dictionary<int, Exercise>> GetByIdsAsync(IEnumerable<int> exerciseIds);
    Task<List<Exercise>> GetExercisesAsync(int? categoryId = null, string? search = null, decimal? scoreMin = null, decimal? scoreMax = null);
    Task<Exercise?> GetExerciseAsync(int id);
    Task<Exercise> CreateExerciseAsync(Exercise exercise);
    Task UpdateExerciseAsync(Exercise exercise);
    Task DeleteExerciseAsync(int id);

    Task<ExerciseMedia> AddMediaAsync(int exerciseId, string mediaType, string fileName);
    Task DeleteMediaAsync(int mediaId);
    Task<List<ExerciseMedia>> GetMediaAsync(int exerciseId);
}
