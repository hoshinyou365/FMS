namespace FMS.Services;

public sealed record JobProgressTemplateStep(string Title, string Description);

public sealed record JobProgressTemplate(string Key, string Name, IReadOnlyList<JobProgressTemplateStep> Steps);

public static class JobProgressTemplateCatalog
{
    public static IReadOnlyList<JobProgressTemplate> Templates { get; } =
    [
        Create("graphic-design", "Graphic Design / Poster Design",
            "Brief & Requirements", "Initial Draft", "Revision & Refinement", "Final Delivery"),
        Create("house-cleaning", "House Cleaning",
            "Living Room", "Kitchen", "Bedroom", "Bathroom", "Final Inspection"),
        Create("web-development", "Web Development",
            "UI/UX Design", "Frontend Development", "Backend Development", "Testing & Debugging", "Deployment"),
        Create("photography", "Photography",
            "Preparation & Planning", "Photoshoot", "Photo Selection & Editing", "Final Delivery"),
        Create("delivery-service", "Delivery Service",
            "Order Confirmation", "Item Pickup", "In Transit", "Delivered"),
        Create("writing-content", "Writing / Content Creation",
            "Research", "First Draft", "Review & Editing", "Final Article Delivery"),
        Create("repair-maintenance", "Repair & Maintenance",
            "Initial Inspection", "Repair Work", "Testing", "Completion & Handover"),
        Create("default", "Default Template",
            "Requirement & Planning", "Work in Progress", "Review & Feedback", "Final Delivery / Completion")
    ];

    public static bool Contains(string key) =>
        Templates.Any(template => string.Equals(template.Key, key, StringComparison.Ordinal));

    public static JobProgressTemplate Get(string key) =>
        Templates.Single(template => string.Equals(template.Key, key, StringComparison.Ordinal));

    public static string Recommend(string? categoryName)
    {
        var category = new string((categoryName ?? "").Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant).ToArray());
        if (category.Contains("clean") || category.Contains("housekeep"))
            return "house-cleaning";
        if (category.Contains("graphic") || category.Contains("poster") || category.Contains("design"))
            return "graphic-design";
        if (category.Contains("web") || category.Contains("software") || category.Contains("development"))
            return "web-development";
        if (category.Contains("photo"))
            return "photography";
        if (category.Contains("deliver") || category.Contains("courier"))
            return "delivery-service";
        if (category.Contains("writ") || category.Contains("content") || category.Contains("copy"))
            return "writing-content";
        if (category.Contains("repair") || category.Contains("maint"))
            return "repair-maintenance";
        return "default";
    }

    private static JobProgressTemplate Create(string key, string name, params string[] titles) =>
        new(key, name, titles.Select(title => new JobProgressTemplateStep(title, "")).ToArray());
}
