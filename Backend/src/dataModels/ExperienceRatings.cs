using System.Text.Json.Serialization;

namespace GYI.src.dataModels;

/// <summary>Only the author's session receives its own score, including votes without a comment.</summary>
public sealed record PersonalRating(int Score, string? Comment, bool CommentHidden);

/// <summary>Comment identifiers and moderation reasons are exclusive to the responsible editor.</summary>
public sealed record RatingComment(int Score, string Comment, DateTime UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CommentId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HiddenReason = null);

/// <summary>Combines all scores with the comments and personal vote visible to the caller.</summary>
public sealed record ExperienceRatings(decimal? AverageScore, int RatingCount,
    PersonalRating? Mine, IReadOnlyList<RatingComment> Comments);
