using TestGemini.Models;

namespace TestGemini.Services;

public interface ITrainingProgramService
{
    Task<string> BuildPromptPreviewAsync(TrainingProgramRequest request, CancellationToken cancellationToken = default);

    Task<TrainingPlanResult> GenerateAsync(TrainingProgramRequest request, string? apiKeyOverride = null, CancellationToken cancellationToken = default);
}
