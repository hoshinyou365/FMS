using FMS.Models;

namespace FMS.Services;

public static class RecommendationCriteria
{
    public static string[] Split(string? text) => (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public static JobRequestFormModel FromJob(JobRequest job) => new()
    {
        Title = job.Title, Description = job.Description, Budget = job.Budget, MinimumBudget = job.MinimumBudget,
        DeadlineUtc = job.DeadlineUtc, CategoryId = job.CategoryId, RequiredSkills = job.RequiredSkills,
        ExpectedDays = job.ExpectedDays, PreferredExperienceLevel = job.PreferredExperienceLevel,
        RequiredLanguages = job.RequiredLanguages, RequiredTimeZoneId = job.RequiredTimeZoneId,
        RequireAllSkills = job.RequireAllSkills, StrictBudget = job.StrictBudget, StrictDeadline = job.StrictDeadline
    };

    public static void Apply(JobRequestFormModel form, JobRequest job)
    {
        job.Title = form.Title.Trim(); job.Description = form.Description.Trim();
        job.Budget = form.Budget; job.MinimumBudget = form.MinimumBudget; job.DeadlineUtc = form.DeadlineUtc?.Date;
        job.CategoryId = form.CategoryId; job.RequiredSkills = Clean(string.Join(", ", Split(form.RequiredSkills)));
        job.ExpectedDays = form.ExpectedDays; job.PreferredExperienceLevel = form.PreferredExperienceLevel;
        job.RequiredLanguages = Clean(string.Join(", ", Split(form.RequiredLanguages)));
        job.RequiredTimeZoneId = Clean(form.RequiredTimeZoneId);
        job.RequireAllSkills = form.RequireAllSkills; job.StrictBudget = form.StrictBudget; job.StrictDeadline = form.StrictDeadline;
    }
}
