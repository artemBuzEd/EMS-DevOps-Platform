using DAL.Entities;

namespace DAL.DTO;

public sealed record ModelJudgement(
    CommentStatus Status,
    string? ReasonCode,
    double ToxicityScore,
    double HateProbability,
    double OffensiveProbability,
    double NeitherProbability,
    string Label,
    string ModelVersion,
    int PolicyVersion,
    DateTime JudgedAt);
