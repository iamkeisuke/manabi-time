namespace ManabiTime.Learning;

// Text is furigana markup (see FuriganaParser). "《》" marks the part of a sentence a question is about.
internal sealed record ChoiceQuestion(string? Instruction, string Prompt, IReadOnlyList<string> Choices, int AnswerIndex);

// Questions shown together; reading units also carry the passage the child reads.
internal sealed record LearningUnit(
    QuestionKind Kind,
    string? Title,
    string? Passage,
    IReadOnlyList<ChoiceQuestion> Questions);
