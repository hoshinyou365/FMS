using FMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

/// <summary>Creates repeatable demo records for local development. Existing user data is never cleared.</summary>
public sealed class DemoDataSeeder(DB db, IPasswordHasher<User> passwordHasher)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        // Keep the complete sample-data operation atomic: either every related record is
        // inserted, or SQL Server rolls the operation back so it can safely be retried.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // A marker account makes repeated local starts idempotent. Existing user data is
        // never cleared or overwritten.
        if (await db.Users.AnyAsync(x => x.Email == "demo.freelancer01@fms.local", cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var categoryNames = new[] { "Graphic Design", "Web Development", "Writing", "Video & Animation", "Digital Marketing", "Business", "Mobile App Development", "UI/UX Design", "Photography", "Translation", "Data Analysis", "SEO", "Virtual Assistance", "音频制作", "E-commerce", "Cybersecurity", "Database Development", "Software Testing", "IT Support", "Cloud Computing" };
        foreach (var name in categoryNames)
            if (!await db.Categories.AnyAsync(x => x.CategoryName == name, cancellationToken))
                db.Categories.Add(new Category { CategoryName = name, Description = $"Demo category for {name.ToLowerInvariant()} services." });
        await db.SaveChangesAsync(cancellationToken);
        var categories = await db.Categories.OrderBy(x => x.CategoryId).Take(20).ToListAsync(cancellationToken);

        var freelancers = new List<FreelancerProfile>();
        var customers = new List<CustomerProfile>();
        for (var i = 1; i <= 20; i++)
        {
            var f = new User { FullName = $"Demo Freelancer {i:00}", Email = $"demo.freelancer{i:00}@fms.local", NormalizedEmail = $"DEMO.FREELANCER{i:00}@FMS.LOCAL", PasswordHash = "", Role = UserRole.Freelancer, CreatedAtUtc = DateTime.UtcNow.AddDays(-i * 4), AccountStatus = AccountStatus.Active };
            f.PasswordHash = passwordHasher.HashPassword(f, "Demo@12345");
            f.FreelancerProfile = new FreelancerProfile { Description = $"Experienced freelance professional {i} delivering reliable digital work and clear communication.", Headline = new[] { "Web Developer", "Graphic Designer", "Content Writer", "Digital Marketer", "UI/UX Designer" }[(i - 1) % 5], Location = "Kota Kinabalu, Sabah", Experience = "2-5 years of project experience", HourlyRate = 25 + i * 5, Availability = true, Rating = 4.2m + (i % 8) * 0.1m, ExperienceLevel = ExperienceLevel.Intermediate, Languages = "English, Malay", TimeZoneId = "Asia/Kuala_Lumpur" };
            db.Users.Add(f); freelancers.Add(f.FreelancerProfile);

            var c = new User { FullName = $"Demo Client {i:00}", Email = $"demo.client{i:00}@fms.local", NormalizedEmail = $"DEMO.CLIENT{i:00}@FMS.LOCAL", PasswordHash = "", Role = UserRole.Customer, CreatedAtUtc = DateTime.UtcNow.AddDays(-i * 3), AccountStatus = AccountStatus.Active };
            c.PasswordHash = passwordHasher.HashPassword(c, "Demo@12345");
            c.CustomerProfile = new CustomerProfile { CompanyName = $"Sample Company {i:00}", BillingAddress = "Kota Kinabalu, Sabah, Malaysia", Country = "Malaysia" };
            db.Users.Add(c); customers.Add(c.CustomerProfile);
        }
        await db.SaveChangesAsync(cancellationToken);

        var skillNames = new[] { "HTML", "CSS", "JavaScript", "C#", "ASP.NET Core", "SQL", "Python", "Java", "Figma", "Photoshop", "Illustrator", "Copywriting", "SEO", "Social Media", "Video Editing", "WordPress", "React", "UI Design", "Data Analysis", "Testing" };
        var skills = new List<Skill>();
        foreach (var name in skillNames)
        {
            var skill = await db.Skills.SingleOrDefaultAsync(x => x.SkillName == name, cancellationToken);
            if (skill == null) { skill = new Skill { SkillName = name, Description = $"{name} professional skill" }; db.Skills.Add(skill); }
            skills.Add(skill);
        }
        var tagNames = new[] { "responsive", "modern", "creative", "professional", "fast-delivery", "business", "branding", "website", "mobile", "marketing", "content", "design", "development", "support", "custom", "SEO", "ecommerce", "database", "video", "social" };
        var tags = new List<Tag>();
        foreach (var name in tagNames)
        {
            var tag = await db.Tags.SingleOrDefaultAsync(x => x.TagName == name, cancellationToken);
            if (tag == null) { tag = new Tag { TagName = name }; db.Tags.Add(tag); }
            tags.Add(tag);
        }
        await db.SaveChangesAsync(cancellationToken);

        for (var i = 0; i < 20; i++)
        {
            var freelancer = freelancers[i % freelancers.Count];
            var service = new Service { FreelancerId = freelancer.FreelancerId, CategoryId = categories[i % categories.Count].CategoryId, ServiceTitle = new[] { "Responsive business website", "Professional logo design", "SEO blog article", "Social media content package", "Mobile app UI design" }[i % 5] + $" - Sample {i + 1:00}", Description = "A sample marketplace service for demonstrating the FMS service catalogue. Scope, delivery and revisions will be agreed with the client.", Subcategory = "General", Price = 100 + (i * 25), DeliveryDays = 5 + (i % 7), ServiceStatus = ServiceStatus.Active };
            service.Packages.Add(new ServicePackage { Tier = ServicePackageTier.Basic, Title = "Basic", Price = service.Price, DeliveryDays = service.DeliveryDays, Features = "Core deliverable, one revision and project communication." });
            service.Packages.Add(new ServicePackage { Tier = ServicePackageTier.Standard, Title = "Standard", Price = service.Price * 1.5m, DeliveryDays = service.DeliveryDays + 2, Features = "Expanded deliverable, two revisions and source files." });
            service.Packages.Add(new ServicePackage { Tier = ServicePackageTier.Premium, Title = "Premium", Price = service.Price * 2m, DeliveryDays = service.DeliveryDays + 3, Features = "Complete deliverable, priority support and three revisions." });
            service.ServiceTags.Add(new ServiceTag { Tag = tags[i] });
            db.Services.Add(service);
            db.Portfolios.Add(new Portfolio { FreelancerId = freelancer.FreelancerId, ProjectTitle = $"Portfolio sample project {i + 1:00}", Description = "A demonstration portfolio entry showcasing previous freelance work.", ProjectUrl = "https://example.com", CreatedDate = DateTime.UtcNow.AddDays(-i) });
            db.FreelancerSkills.Add(new FreelancerSkill { FreelancerProfile = freelancer, Skill = skills[i] });
        }
        await db.SaveChangesAsync(cancellationToken);

        var jobs = new List<JobRequest>();
        for (var i = 0; i < 20; i++)
        {
            var job = new JobRequest { CustomerId = customers[i % customers.Count].CustomerId, Title = new[] { "Build a company website", "Design a brand identity", "Write website content", "Create social media graphics", "Design a mobile app prototype" }[i % 5] + $" - Sample {i + 1:00}", Description = "Sample client job request created for testing the FMS job board and application workflow.", Budget = 500 + i * 100, MinimumBudget = 300 + i * 50, CategoryId = categories[i % categories.Count].CategoryId, RequiredSkills = skillNames[i % skillNames.Length], ExpectedDays = 14 + (i % 10), PreferredExperienceLevel = ExperienceLevel.Intermediate, RequiredLanguages = "English", CreatedAtUtc = DateTime.UtcNow.AddDays(-i), Status = JobRequestStatus.Open };
            jobs.Add(job); db.JobRequests.Add(job);
        }
        await db.SaveChangesAsync(cancellationToken);

        for (var i = 0; i < 20; i++)
        {
            var freelancer = freelancers[i % freelancers.Count];
            db.JobProposals.Add(new JobProposal { JobRequestId = jobs[i].JobRequestId, FreelancerId = freelancer.FreelancerId, CoverLetter = "Hello, I reviewed your project requirements and would be happy to help. I can provide quality work, regular updates and clear communication.", BidAmount = 450 + i * 75, EstimatedDays = 10 + (i % 8), SubmittedAtUtc = DateTime.UtcNow.AddDays(-i), Status = JobApplicationStatus.Pending });
            var customerUserId = customers[i % customers.Count].CustomerId;
            var freelancerUserId = freelancer.FreelancerId;
            db.Messages.Add(new Message { SenderId = customerUserId, ReceiverId = freelancerUserId, MessageContent = "Hello! I would like to discuss the project requirements.", SentDate = DateTime.UtcNow.AddHours(-i), IsRead = i % 2 == 0 });
            db.Notifications.Add(new Notification { UserId = freelancerUserId, NotificationType = NotificationType.ProjectRequest, Title = "New demo job opportunity", Content = "A sample client has posted a project that may match your skills.", RelatedProjectId = jobs[i].JobRequestId, EventKey = $"fms-demo-seed-notification-{i + 1:00}", CreatedDate = DateTime.UtcNow.AddHours(-i), IsRead = false });
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
