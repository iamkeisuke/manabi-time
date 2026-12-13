using System.IO;
using System.Text.Json.Serialization;
using ManabiTime.Diagnostics;
using ManabiTime.Learning;
using ManabiTime.Learning.Ai;
using AiEndpointValidator = ManabiTime.Learning.Ai.AiEndpoint;

namespace ManabiTime.Configuration;

internal sealed record AppSettings(
    [property: JsonRequired] int PlayMinutes,
    int Level,
    int QuestionCount,
    string PinSalt,
    string PinHash)
{
    public const int MinPlayMinutes = 1;
    public const int MaxPlayMinutes = 1440;
    public const int DefaultPlayMinutes = 30;
    public const int DefaultQuestionCount = 5;
    public const int DefaultReadingQuestionsPerPassage = 3;

    // Added after the first release; older settings files load with these defaults.
    public QuestionMix Mix { get; init; } = QuestionMix.MathOnly;
    public ReadingCountUnit ReadingCount { get; init; } = ReadingCountUnit.PerQuestion;
    public int ReadingQuestionsPerPassage { get; init; } = DefaultReadingQuestionsPerPassage;
    public string? AiEndpoint { get; init; }
    public string? AiDeployment { get; init; }
    public int LogMaxSizeMiB { get; init; } = LocalLog.DefaultMaxSizeMiB;

    public bool HasAiEndpoint => AiEndpoint is not null && AiDeployment is not null;

    public AiConnection? CreateAiConnection(string? apiKey) =>
        HasAiEndpoint && !string.IsNullOrEmpty(apiKey) ? new AiConnection(AiEndpoint!, AiDeployment!, apiKey) : null;

    public static AppSettings Create(int playMinutes, int level, int questionCount, string pin)
    {
        (string salt, string hash) = PinHasher.Hash(pin);
        return new AppSettings(playMinutes, level, questionCount, salt, hash).Validated();
    }

    public AppSettings WithPin(string pin)
    {
        (string salt, string hash) = PinHasher.Hash(pin);
        return (this with { PinSalt = salt, PinHash = hash }).Validated();
    }

    public bool VerifyPin(string pin) => PinHasher.Verify(pin, PinSalt, PinHash);

    public AppSettings Validated()
    {
        if (PlayMinutes is < MinPlayMinutes or > MaxPlayMinutes
            || QuestionCount is < LearningSession.MinQuestions or > LearningSession.MaxQuestions
            || !DifficultyLevel.IsValid(Level)
            || Mix is null
            || !Mix.IsValid
            || !Enum.IsDefined(ReadingCount)
            || ReadingQuestionsPerPassage is < QuestionPlanner.MinReadingQuestionsPerPassage or > QuestionPlanner.MaxReadingQuestionsPerPassage
            || LogMaxSizeMiB < 1
            || (AiEndpoint is not null && (!AiEndpointValidator.TryNormalize(AiEndpoint, out string endpoint) || endpoint != AiEndpoint))
            || (AiDeployment is not null && !AiEndpointValidator.IsValidDeployment(AiDeployment))
            || string.IsNullOrEmpty(PinSalt)
            || string.IsNullOrEmpty(PinHash))
        {
            throw new InvalidDataException("Settings contain out-of-range values.");
        }

        return this;
    }
}
