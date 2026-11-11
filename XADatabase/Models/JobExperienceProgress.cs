using XADatabase.Localization;
using System;
using XADatabase.Database;

namespace XADatabase.Models;

/// <summary>Per-level EXP presentation; unlock evidence stays owned by JobAvailability.</summary>
public sealed record JobExperienceProgress(float Fraction, string Label, string Tooltip, bool IsKnown, bool IsCapped)
{
    internal UiMessage? LabelMessage { get; init; }
    internal UiMessage? TooltipMessage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string LabelDisplay => UiMessage.Resolve(LabelMessage, Label);
    [System.Text.Json.Serialization.JsonIgnore]
    public string TooltipDisplay => UiMessage.Resolve(TooltipMessage, Tooltip);

    // Presentation metadata is excluded from the original record's value contract.
    public bool Equals(JobExperienceProgress? other)
        => other is not null && Fraction.Equals(other.Fraction) && Label == other.Label && Tooltip == other.Tooltip
            && IsKnown == other.IsKnown && IsCapped == other.IsCapped;

    public override int GetHashCode() => HashCode.Combine(Fraction, Label, Tooltip, IsKnown, IsCapped);

    private static JobExperienceProgress Create(float fraction, UiMessage label, UiMessage tooltip, bool known, bool capped)
        => new(fraction, label.Original, tooltip.Original, known, capped) { LabelMessage = label, TooltipMessage = tooltip };

    public static JobExperienceProgress For(JobDisplayEntry job)
    {
        if (!job.IsAvailable || job.Level <= 0)
            return Create(0f, job.IsUnknown ? UiMessage.Key("S3229D16CA643CB86") : UiMessage.Key("SA424E33D90931D1E"),
                UiMessage.Key("S6CAC174B20EED633"), false, false);

        var cap = job.LevelCap > 0 ? job.LevelCap : JobLevelCaps.ForAbbreviation(job.Abbreviation);
        if (cap > 0 && job.Level >= cap)
            return Create(1f, UiMessage.Key("S2D9C014A222DB12A"), UiMessage.Format("SF6D138F3CF697C27", cap), true, true);

        if (job.Experience is not { } experience || experience < 0 ||
            job.ExperienceRequired is not { } required || required <= 0 ||
            job.ExperienceOwnerContentId == 0 || !SnapshotTime.TryParseUtc(job.ExperienceCapturedUtc, out var captured))
            return Create(0f, UiMessage.Key("SE35DC648BBCD2B96"),
                UiMessage.Key("S5B74691D55D47B39"), false, false);

        var fraction = Math.Clamp((double)experience / required, 0d, 1d);
        return Create((float)fraction, UiMessage.Format("S5F4A69C07975E1AA", fraction * 100),
            UiMessage.Format("SC2E11723919F5E0E", job.Level, experience, required, SnapshotTime.FormatLocal(captured)),
            true, false);
    }
}
