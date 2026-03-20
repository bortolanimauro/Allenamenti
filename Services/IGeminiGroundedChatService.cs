using TestGemini.Models;

namespace TestGemini.Services;

public interface IGeminiGroundedChatService
{
    bool IsConfigured { get; }

    string Model { get; }

    Task WarmupSummariesAsync(IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken = default);

    Task<GroundedChatResult> AskAsync(string question, IReadOnlyCollection<string> documentIds, CancellationToken cancellationToken = default);

    Task<GroundedChatResult> AskAsync(string question, IReadOnlyCollection<string> documentIds, string apiKeyOverride, CancellationToken cancellationToken = default);
}
