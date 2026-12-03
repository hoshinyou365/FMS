using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace FMS.Models;

public class DB(DbContextOptions options) : DbContext(options)
{
    public DbSet<User> Users { get; set; } = null!;
    public DbSet<FreelancerProfile> FreelancerProfiles { get; set; } = null!;
    public DbSet<CustomerProfile> CustomerProfiles { get; set; } = null!;
    public DbSet<Category> Categories { get; set; } = null!;
    public DbSet<Service> Services { get; set; } = null!;
    public DbSet<ServiceImage> ServiceImages { get; set; } = null!;
    public DbSet<Order> Orders { get; set; } = null!;
    public DbSet<OrderItem> OrderItems { get; set; } = null!;
    public DbSet<Payment> Payments { get; set; } = null!;
    public DbSet<Review> Reviews { get; set; } = null!;
    public DbSet<ReviewModeration> ReviewModerations { get; set; } = null!;
    public DbSet<Message> Messages { get; set; } = null!;
    public DbSet<Portfolio> Portfolios { get; set; } = null!;
    public DbSet<Notification> Notifications { get; set; } = null!;
    public DbSet<FreelancerSkill> FreelancerSkills { get; set; } = null!;
    public DbSet<Skill> Skills { get; set; } = null!;
    public DbSet<ServiceTag> ServiceTags { get; set; } = null!;
    public DbSet<Tag> Tags { get; set; } = null!;
    public DbSet<JobRequest> JobRequests { get; set; } = null!;
    public DbSet<JobProposal> JobProposals { get; set; } = null!;
    public DbSet<ProjectMilestone> ProjectMilestones { get; set; } = null!;
    public DbSet<ProjectPayment> ProjectPayments { get; set; } = null!;
    public DbSet<ProjectContract> ProjectContracts { get; set; } = null!;
    public DbSet<PrivateFile> PrivateFiles { get; set; } = null!;
    public DbSet<ProjectUpdate> ProjectUpdates { get; set; } = null!;
    public DbSet<ProjectSubmission> ProjectSubmissions { get; set; } = null!;
    public DbSet<JobDetails> JobDetails { get; set; } = null!;
    public DbSet<JobDetailsReference> JobDetailsReferences { get; set; } = null!;
    public DbSet<ProgressUpdate> ProgressUpdates { get; set; } = null!;
    public DbSet<CustomerEnquiry> CustomerEnquiries { get; set; } = null!;
    public DbSet<EnquiryReply> EnquiryReplies { get; set; } = null!;
    public DbSet<AccountAudit> AccountAudits { get; set; } = null!;
    public DbSet<PlatformCommission> PlatformCommissions { get; set; } = null!;
    public DbSet<ServicePromotion> ServicePromotions { get; set; } = null!;
    public DbSet<FreelancerSubscription> FreelancerSubscriptions { get; set; } = null!;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAuditIsAppendOnly();
        EnsureContractEvidenceIsPreserved();
        EnsureProjectProgressIsPreserved();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureAuditIsAppendOnly();
        EnsureContractEvidenceIsPreserved();
        EnsureProjectProgressIsPreserved();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureAuditIsAppendOnly()
    {
        if (ChangeTracker.Entries<AccountAudit>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Account audit records cannot be changed or deleted by the application.");
    }

    private void EnsureContractEvidenceIsPreserved()
    {
        foreach (var entry in ChangeTracker.Entries<ProjectContract>())
        {
            if (entry.State == EntityState.Deleted)
                throw new InvalidOperationException("Project contract records cannot be deleted.");

            if (entry.State != EntityState.Modified)
                continue;

            var snapshotProperties = new[]
            {
                nameof(ProjectContract.JobRequestId),
                nameof(ProjectContract.JobProposalId),
                nameof(ProjectContract.ClientId),
                nameof(ProjectContract.FreelancerId),
                nameof(ProjectContract.Version),
                nameof(ProjectContract.ParentContractId),
                nameof(ProjectContract.ClientFullName),
                nameof(ProjectContract.ClientEmail),
                nameof(ProjectContract.FreelancerFullName),
                nameof(ProjectContract.FreelancerEmail),
                nameof(ProjectContract.ProjectTitle),
                nameof(ProjectContract.ProjectDescription),
                nameof(ProjectContract.ScopeOfWork),
                nameof(ProjectContract.ExpectedDeliverables),
                nameof(ProjectContract.Requirements),
                nameof(ProjectContract.FreelancerProposal),
                nameof(ProjectContract.AgreedAmount),
                nameof(ProjectContract.PaymentMethod),
                nameof(ProjectContract.PaymentTerms),
                nameof(ProjectContract.PaymentSchedule),
                nameof(ProjectContract.StartDateUtc),
                nameof(ProjectContract.ExpectedCompletionDateUtc),
                nameof(ProjectContract.DeadlineUtc),
                nameof(ProjectContract.ClientResponsibilities),
                nameof(ProjectContract.FreelancerResponsibilities),
                nameof(ProjectContract.TermsAndConditions),
                nameof(ProjectContract.Addendum),
                nameof(ProjectContract.CreatedByUserId),
                nameof(ProjectContract.CreatedAtUtc)
            };

            if (snapshotProperties.Any(property => entry.Property(property).IsModified))
                throw new InvalidOperationException("Project contract content is immutable; create a new contract version to make changes.");

            if (entry.Property(nameof(ProjectContract.ClientAcceptedAtUtc)).OriginalValue is not null
                    && entry.Property(nameof(ProjectContract.ClientAcceptedAtUtc)).IsModified
                || entry.Property(nameof(ProjectContract.FreelancerAcceptedAtUtc)).OriginalValue is not null
                    && entry.Property(nameof(ProjectContract.FreelancerAcceptedAtUtc)).IsModified)
                throw new InvalidOperationException("A recorded contract acceptance cannot be changed or removed.");
        }
    }

    private void EnsureProjectProgressIsPreserved()
    {
        foreach (var entry in ChangeTracker.Entries<JobDetails>())
        {
            if (entry.State == EntityState.Deleted)
                throw new InvalidOperationException("Job details cannot be deleted; update the details to preserve the project record.");
        }

        foreach (var entry in ChangeTracker.Entries<ProgressUpdate>())
        {
            if (entry.State == EntityState.Deleted
                && Equals(entry.Property(nameof(ProgressUpdate.Status)).OriginalValue, ProgressUpdateStatus.Submitted))
                throw new InvalidOperationException("Submitted progress updates cannot be deleted.");

            if (entry.State != EntityState.Modified
                || !Equals(entry.Property(nameof(ProgressUpdate.Status)).OriginalValue, ProgressUpdateStatus.Submitted))
                continue;

            var protectedProperties = new[]
            {
                nameof(ProgressUpdate.JobDetailsId),
                nameof(ProgressUpdate.FreelancerId),
                nameof(ProgressUpdate.ProgressPercentage),
                nameof(ProgressUpdate.Description),
                nameof(ProgressUpdate.ProofFileId),
                nameof(ProgressUpdate.SubmittedAtUtc)
            };
            if (protectedProperties.Any(property => entry.Property(property).IsModified))
                throw new InvalidOperationException("Submitted progress updates are immutable.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccountAudit>(entity =>
        {
            entity.Property(audit => audit.Action).HasMaxLength(30).IsRequired();
            entity.Property(audit => audit.Reason).HasMaxLength(500).IsRequired();
            entity.HasIndex(audit => new { audit.OccurredAtUtc, audit.AccountAuditId });
            entity.HasOne(audit => audit.Actor).WithMany().HasForeignKey(audit => audit.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(audit => audit.Target).WithMany().HasForeignKey(audit => audit.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CustomerEnquiry>(entity =>
        {
            entity.Property(enquiry => enquiry.Subject).HasMaxLength(200).IsRequired();
            entity.Property(enquiry => enquiry.Description).HasMaxLength(5000).IsRequired();
            entity.Property(enquiry => enquiry.RowVersion).IsRowVersion();
            entity.HasIndex(enquiry => new { enquiry.CustomerId, enquiry.UpdatedAtUtc });
            entity.HasIndex(enquiry => new { enquiry.Status, enquiry.UpdatedAtUtc });
            entity.HasOne(enquiry => enquiry.Customer).WithMany()
                .HasForeignKey(enquiry => enquiry.CustomerId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_CustomerEnquiries_Status", "[Status] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_CustomerEnquiries_Category", "[Category] IN (1, 2, 3, 4, 5)");
                table.HasCheckConstraint("CK_CustomerEnquiries_Priority", "[Priority] IN (1, 2, 3)");
            });
        });

        modelBuilder.Entity<EnquiryReply>(entity =>
        {
            entity.Property(reply => reply.Content).HasMaxLength(5000).IsRequired();
            entity.HasOne(reply => reply.Enquiry).WithMany(enquiry => enquiry.Replies)
                .HasForeignKey(reply => reply.CustomerEnquiryId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(reply => reply.Author).WithMany()
                .HasForeignKey(reply => reply.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(user => user.Id).HasColumnName("UserID");
            entity.HasIndex(user => user.NormalizedEmail).IsUnique();
            entity.Property(user => user.FullName).HasMaxLength(100).IsRequired();
            entity.Property(user => user.Email).HasMaxLength(254).IsRequired();
            entity.Property(user => user.NormalizedEmail).HasMaxLength(450).IsRequired();
            entity.Property(user => user.PasswordHash).HasColumnName("Password").HasMaxLength(500).IsRequired();
            entity.Property(user => user.PhoneNumber).HasMaxLength(32);
            entity.Property(user => user.ProfilePicture).HasMaxLength(2048);
            entity.Property(user => user.Role).HasConversion<int>().HasColumnName("UserRole");
            entity.Property(user => user.CreatedAtUtc).HasColumnName("RegistrationDate");
            entity.Property(user => user.AccountStatus).HasConversion<int>()
                .HasSentinel(default(AccountStatus)).HasDefaultValue(AccountStatus.Active);
            entity.Property(user => user.AuthorizationVersion).HasDefaultValue(0L).IsConcurrencyToken();
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Users_Role", "[UserRole] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_Users_AccountStatus", "[AccountStatus] IN (1, 2)");
            });
        });

        modelBuilder.Entity<FreelancerProfile>(entity =>
        {
            entity.HasKey(profile => profile.FreelancerId);
            entity.Property(profile => profile.Description).HasMaxLength(4000);
            entity.Property(profile => profile.Experience).HasMaxLength(2000);
            entity.Property(profile => profile.HourlyRate).HasPrecision(18, 2);
            entity.Property(profile => profile.PortfolioUrl).HasMaxLength(2048);
            entity.Property(profile => profile.Languages).HasMaxLength(300);
            entity.Property(profile => profile.TimeZoneId).HasMaxLength(100);
            entity.Property(profile => profile.Rating).HasPrecision(3, 2).HasDefaultValue(0m);
            entity.HasOne(profile => profile.ResumeFile)
                .WithMany()
                .HasForeignKey(profile => profile.ResumeFileId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(profile => profile.User)
                .WithOne(user => user.FreelancerProfile)
                .HasForeignKey<FreelancerProfile>(profile => profile.FreelancerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_FreelancerProfiles_Rating", "[Rating] >= 0 AND [Rating] <= 5"));
        });

        modelBuilder.Entity<CustomerProfile>(entity =>
        {
            entity.HasKey(profile => profile.CustomerId);
            entity.Property(profile => profile.CompanyName).HasMaxLength(200);
            entity.Property(profile => profile.BillingAddress).HasMaxLength(1000);
            entity.Property(profile => profile.Country).HasMaxLength(100);
            entity.HasOne(profile => profile.User)
                .WithOne(user => user.CustomerProfile)
                .HasForeignKey<CustomerProfile>(profile => profile.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.Property(category => category.CategoryName).HasMaxLength(120).IsRequired();
            entity.Property(category => category.Description).HasMaxLength(1000);
            entity.HasIndex(category => category.CategoryName).IsUnique();
        });

        modelBuilder.Entity<Service>(entity =>
        {
            entity.Property(service => service.ServiceTitle).HasMaxLength(200).IsRequired();
            entity.Property(service => service.Description).HasMaxLength(5000).IsRequired();
            entity.Property(service => service.Price).HasPrecision(18, 2);
            entity.Property(service => service.ServiceStatus).HasConversion<int>()
                .HasSentinel(default(ServiceStatus)).HasDefaultValue(ServiceStatus.Active);
            entity.HasOne(service => service.FreelancerProfile)
                .WithMany(profile => profile.Services)
                .HasForeignKey(service => service.FreelancerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(service => service.Category)
                .WithMany(category => category.Services)
                .HasForeignKey(service => service.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Services_Price", "[Price] >= 0"));
        });

        modelBuilder.Entity<ServiceImage>(entity =>
        {
            entity.Property(image => image.ImagePath)
                .HasMaxLength(500)
                .IsRequired();

            entity.HasOne(image => image.Service)
                .WithMany(service => service.Images)
                .HasForeignKey(image => image.ServiceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.Property(order => order.TotalAmount).HasPrecision(18, 2);
            entity.Property(order => order.OrderStatus).HasConversion<int>()
                .HasSentinel(default(OrderStatus)).HasDefaultValue(OrderStatus.Pending);
            entity.HasOne(order => order.CustomerProfile)
                .WithMany(profile => profile.Orders)
                .HasForeignKey(order => order.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Orders_TotalAmount", "[TotalAmount] >= 0"));
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.Property(item => item.UnitPrice).HasPrecision(18, 2);
            entity.Property(item => item.Requirements).HasMaxLength(4000);
            entity.HasOne(item => item.Order)
                .WithMany(order => order.OrderItems)
                .HasForeignKey(item => item.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Service)
                .WithMany(service => service.OrderItems)
                .HasForeignKey(item => item.ServiceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_OrderItems_Quantity", "[Quantity] > 0"));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_OrderItems_UnitPrice", "[UnitPrice] >= 0"));
        });

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.Property(payment => payment.Amount).HasPrecision(18, 2);
            entity.Property(payment => payment.PaymentMethod).HasConversion<int>();
            entity.Property(payment => payment.PaymentStatus).HasConversion<int>()
                .HasSentinel(default(PaymentStatus)).HasDefaultValue(PaymentStatus.Pending);
            entity.Property(payment => payment.TransactionReference).HasMaxLength(200).IsRequired();
            entity.HasIndex(payment => payment.TransactionReference)
                .IsUnique()
                .HasFilter("[TransactionReference] IS NOT NULL");
            entity.HasOne(payment => payment.Order)
                .WithMany(order => order.Payments)
                .HasForeignKey(payment => payment.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Payments_Amount", "[Amount] >= 0"));
        });

        modelBuilder.Entity<Review>(entity =>
        {
            entity.Property(review => review.Title).HasMaxLength(120).IsRequired();
            entity.Property(review => review.Comment).HasMaxLength(2000);
            entity.Property(review => review.RowVersion).IsRowVersion();
            entity.HasQueryFilter(review => review.DeletedAtUtc == null);
            entity.HasIndex(review => review.OrderId).IsUnique()
                .HasFilter("[OrderId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
            entity.HasIndex(review => review.OrderItemId).IsUnique()
                .HasFilter("[OrderItemId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
            entity.HasIndex(review => new { review.OrderItemId, review.OrderId }).IsUnique()
                .HasFilter("[OrderItemId] IS NOT NULL AND [OrderId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
            entity.HasIndex(review => new { review.JobRequestId, review.AuthorUserId }).IsUnique()
                .HasFilter("[JobRequestId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
            entity.HasOne(review => review.Order).WithMany()
                .HasForeignKey(review => review.OrderId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(review => review.OrderItem)
                .WithOne(item => item.Review)
                .HasForeignKey<Review>(review => new { review.OrderItemId, review.OrderId })
                .HasPrincipalKey<OrderItem>(item => new { item.OrderItemId, item.OrderId })
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(review => review.JobRequest).WithMany()
                .HasForeignKey(review => review.JobRequestId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(review => review.CustomerProfile)
                .WithMany(profile => profile.Reviews)
                .HasForeignKey(review => review.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(review => review.Author)
                .WithMany()
                .HasForeignKey(review => review.AuthorUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Reviews_Rating", "[Rating] >= 1 AND [Rating] <= 5");
                table.HasCheckConstraint(
                    "CK_Reviews_Source",
                    "(([OrderId] IS NOT NULL AND [OrderItemId] IS NOT NULL AND [JobRequestId] IS NULL) OR ([OrderId] IS NULL AND [OrderItemId] IS NULL AND [JobRequestId] IS NOT NULL))");
            });
        });

        modelBuilder.Entity<ReviewModeration>(entity =>
        {
            entity.Property(entry => entry.Reason).HasMaxLength(500).IsRequired();
            entity.HasQueryFilter(entry => entry.Review.DeletedAtUtc == null);
            entity.HasOne(entry => entry.Review).WithMany(review => review.Moderations)
                .HasForeignKey(entry => entry.ReviewId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(entry => entry.Admin).WithMany()
                .HasForeignKey(entry => entry.AdminId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Message>(entity =>
        {
            entity.Property(message => message.MessageContent).HasMaxLength(8000).IsRequired();
            entity.HasOne(message => message.Sender)
                .WithMany(user => user.SentMessages)
                .HasForeignKey(message => message.SenderId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(message => message.Receiver)
                .WithMany(user => user.ReceivedMessages)
                .HasForeignKey(message => message.ReceiverId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Portfolio>(entity =>
        {
            entity.Property(item => item.ProjectTitle).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(3000);
            entity.Property(item => item.ImageUrl).HasMaxLength(2048);
            entity.Property(item => item.ProjectUrl).HasMaxLength(2048);
            entity.HasOne(item => item.FreelancerProfile)
                .WithMany(profile => profile.PortfolioItems)
                .HasForeignKey(item => item.FreelancerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.AttachmentFile)
                .WithMany()
                .HasForeignKey(item => item.AttachmentFileId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PrivateFile>(entity =>
        {
            entity.Property(file => file.StorageName).HasMaxLength(64).IsRequired();
            entity.Property(file => file.OriginalFileName).HasMaxLength(255).IsRequired();
            entity.Property(file => file.ContentType).HasMaxLength(100).IsRequired();
            entity.HasIndex(file => file.StorageName).IsUnique();
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(file => file.OwnerUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.Property(notification => notification.NotificationType).HasConversion<int>();
            entity.Property(notification => notification.Title).HasMaxLength(200).IsRequired();
            entity.Property(notification => notification.Content).HasMaxLength(4000).IsRequired();
            entity.Property(notification => notification.EventKey).HasMaxLength(200).IsRequired();
            entity.HasIndex(notification => notification.EventKey).IsUnique();
            entity.HasIndex(notification => new { notification.UserId, notification.IsRead, notification.CreatedDate });
            entity.HasOne(notification => notification.User)
                .WithMany(user => user.Notifications)
                .HasForeignKey(notification => notification.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(notification => notification.RelatedProject)
                .WithMany()
                .HasForeignKey(notification => notification.RelatedProjectId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(notification => notification.RelatedOrder)
                .WithMany()
                .HasForeignKey(notification => notification.RelatedOrderId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Skill>(entity =>
        {
            entity.Property(skill => skill.SkillName).HasMaxLength(120).IsRequired();
            entity.Property(skill => skill.Description).HasMaxLength(1000);
            entity.HasIndex(skill => skill.SkillName).IsUnique();
        });

        modelBuilder.Entity<FreelancerSkill>(entity =>
        {
            entity.HasKey(item => new { item.FreelancerId, item.SkillId });
            entity.HasOne(item => item.FreelancerProfile)
                .WithMany(profile => profile.FreelancerSkills)
                .HasForeignKey(item => item.FreelancerId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Skill)
                .WithMany(skill => skill.FreelancerSkills)
                .HasForeignKey(item => item.SkillId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Tag>(entity =>
        {
            entity.Property(tag => tag.TagName).HasMaxLength(80).IsRequired();
            entity.HasIndex(tag => tag.TagName).IsUnique();
        });

        modelBuilder.Entity<ServiceTag>(entity =>
        {
            entity.HasKey(item => new { item.ServiceId, item.TagId });
            entity.HasOne(item => item.Service)
                .WithMany(service => service.ServiceTags)
                .HasForeignKey(item => item.ServiceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Tag)
                .WithMany(tag => tag.ServiceTags)
                .HasForeignKey(item => item.TagId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<JobRequest>(entity =>
        {
            entity.Property(job => job.Title).HasMaxLength(200).IsRequired();
            entity.Property(job => job.Description).HasMaxLength(4000).IsRequired();
            entity.Property(job => job.Budget).HasPrecision(18, 2);
            entity.Property(job => job.MinimumBudget).HasPrecision(18, 2);
            entity.Property(job => job.RequiredSkills).HasMaxLength(1000);
            entity.Property(job => job.RequiredLanguages).HasMaxLength(300);
            entity.Property(job => job.RequiredTimeZoneId).HasMaxLength(100);
            entity.HasOne(job => job.Category).WithMany().HasForeignKey(job => job.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.Property(job => job.Status).HasConversion<int>()
                .HasSentinel(default(JobRequestStatus)).HasDefaultValue(JobRequestStatus.Open);
            entity.HasOne(job => job.HiredFreelancer)
                .WithMany()
                .HasForeignKey(job => job.HiredFreelancerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(job => job.CustomerProfile)
                .WithMany(profile => profile.JobRequests)
                .HasForeignKey(job => job.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_JobRequests_Budget", "[Budget] IS NULL OR [Budget] >= 0"));
            entity.ToTable(table => table.HasCheckConstraint("CK_JobRequests_RecommendationCriteria",
                "([MinimumBudget] IS NULL OR ([MinimumBudget] >= 0 AND [Budget] IS NOT NULL AND [MinimumBudget] <= [Budget])) AND ([ExpectedDays] IS NULL OR [ExpectedDays] BETWEEN 1 AND 3650) AND ([PreferredExperienceLevel] IS NULL OR [PreferredExperienceLevel] IN (1, 2, 3))"));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_JobRequests_PaymentPlan", "[PaymentPlan] IS NULL OR [PaymentPlan] IN (1, 2)"));
        });

        modelBuilder.Entity<JobProposal>(entity =>
        {
            entity.Property(application => application.CoverLetter).HasMaxLength(4000).IsRequired();
            entity.Property(application => application.BidAmount).HasPrecision(18, 2);
            entity.Property(application => application.Status).HasConversion<int>()
                .HasSentinel(default(JobApplicationStatus)).HasDefaultValue(JobApplicationStatus.Pending);
            entity.HasIndex(application => new { application.JobRequestId, application.FreelancerId }).IsUnique();
            entity.HasOne(application => application.JobRequest)
                .WithMany(job => job.Proposals)
                .HasForeignKey(application => application.JobRequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(application => application.FreelancerProfile)
                .WithMany(profile => profile.Proposals)
                .HasForeignKey(application => application.FreelancerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(application => application.ResumeFile)
                .WithMany()
                .HasForeignKey(application => application.ResumeFileId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_JobProposals_BidAmount", "[BidAmount] > 0");
                table.HasCheckConstraint("CK_JobProposals_EstimatedDays", "[EstimatedDays] > 0");
                table.HasCheckConstraint("CK_JobProposals_Status", "[Status] IN (1, 2, 3, 4)");
            });
        });

        modelBuilder.Entity<ProjectMilestone>(entity =>
        {
            entity.Property(milestone => milestone.Title).HasMaxLength(200).IsRequired();
            entity.Property(milestone => milestone.Description).HasMaxLength(2000);
            entity.Property(milestone => milestone.ProgressUpdate).HasMaxLength(2000);
            entity.Property(milestone => milestone.SortOrder).HasDefaultValue(0);
            entity.Property(milestone => milestone.PaymentAmount).HasPrecision(18, 2);
            entity.Property(milestone => milestone.Status).HasConversion<int>()
                .HasSentinel(default(MilestoneStatus)).HasDefaultValue(MilestoneStatus.Pending);
            entity.HasOne(milestone => milestone.JobRequest)
                .WithMany(job => job.Milestones)
                .HasForeignKey(milestone => milestone.JobRequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ProjectMilestones_Status", "[Status] IN (1, 2, 3, 4, 5, 6)"));
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_ProjectMilestones_PaymentAmount", "[PaymentAmount] IS NULL OR [PaymentAmount] > 0"));
        });

        modelBuilder.Entity<ProjectPayment>(entity =>
        {
            entity.Property(payment => payment.Amount).HasPrecision(18, 2);
            entity.Property(payment => payment.PaymentMethod).HasConversion<int>();
            entity.Property(payment => payment.PaymentStatus).HasConversion<int>()
                .HasSentinel(default(PaymentStatus)).HasDefaultValue(PaymentStatus.Pending);
            entity.Property(payment => payment.TransactionReference).HasMaxLength(200);
            entity.HasIndex(payment => payment.ProjectMilestoneId)
                .IsUnique()
                .HasFilter("[ProjectMilestoneId] IS NOT NULL");
            entity.HasIndex(payment => payment.JobRequestId)
                .IsUnique()
                .HasDatabaseName("IX_ProjectPayments_JobRequestId_FullProject")
                .HasFilter("[ProjectMilestoneId] IS NULL");
            entity.HasOne(payment => payment.JobRequest)
                .WithMany(job => job.ProjectPayments)
                .HasForeignKey(payment => payment.JobRequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(payment => payment.CustomerProfile)
                .WithMany()
                .HasForeignKey(payment => payment.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(payment => payment.FreelancerProfile)
                .WithMany()
                .HasForeignKey(payment => payment.FreelancerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(payment => payment.VerifiedByAdminId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProjectPayments_Amount", "[Amount] > 0");
                table.HasCheckConstraint("CK_ProjectPayments_AttemptNumber", "[AttemptNumber] > 0");
                table.HasCheckConstraint(
                    "CK_ProjectPayments_SuccessVerified",
                    "[PaymentStatus] <> 2 OR ([VerifiedAtUtc] IS NOT NULL AND [VerifiedByAdminId] IS NOT NULL)");
            });
        });

        modelBuilder.Entity<PlatformCommission>(entity =>
        {
            entity.Property(item => item.GrossAmount).HasPrecision(18, 2);
            entity.Property(item => item.CommissionRate).HasPrecision(5, 2);
            entity.Property(item => item.CommissionAmount).HasPrecision(18, 2);
            entity.HasIndex(item => item.ProjectPaymentId).IsUnique();
            entity.HasOne(item => item.ProjectPayment).WithMany().HasForeignKey(item => item.ProjectPaymentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.JobRequest).WithMany().HasForeignKey(item => item.JobRequestId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.FreelancerProfile).WithMany().HasForeignKey(item => item.FreelancerId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ServicePromotion>(entity =>
        {
            entity.Property(item => item.PackageCode).HasMaxLength(40).IsRequired();
            entity.Property(item => item.TransactionReference).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Amount).HasPrecision(18, 2);
            entity.Property(item => item.PaymentStatus).HasConversion<int>();
            entity.HasIndex(item => new { item.ServiceId, item.ExpiresAtUtc });
            entity.HasOne(item => item.Service).WithMany().HasForeignKey(item => item.ServiceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.FreelancerProfile).WithMany().HasForeignKey(item => item.FreelancerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(item => item.VerifiedByAdminId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<FreelancerSubscription>(entity =>
        {
            entity.Property(item => item.PlanCode).HasMaxLength(30).IsRequired();
            entity.Property(item => item.TransactionReference).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Amount).HasPrecision(18, 2);
            entity.Property(item => item.PaymentStatus).HasConversion<int>();
            entity.HasIndex(item => new { item.FreelancerId, item.ExpiresAtUtc });
            entity.HasOne(item => item.FreelancerProfile).WithMany().HasForeignKey(item => item.FreelancerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(item => item.VerifiedByAdminId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ProjectContract>(entity =>
        {
            entity.Property(contract => contract.ContractStatus).HasConversion<int>();
            entity.Property(contract => contract.AgreedAmount).HasPrecision(18, 2);
            entity.Property(contract => contract.ClientFullName).HasMaxLength(100).IsRequired();
            entity.Property(contract => contract.ClientEmail).HasMaxLength(254).IsRequired();
            entity.Property(contract => contract.FreelancerFullName).HasMaxLength(100).IsRequired();
            entity.Property(contract => contract.FreelancerEmail).HasMaxLength(254).IsRequired();
            entity.Property(contract => contract.ProjectTitle).HasMaxLength(200).IsRequired();
            entity.Property(contract => contract.ProjectDescription).HasMaxLength(4000).IsRequired();
            entity.Property(contract => contract.ScopeOfWork).HasMaxLength(4000).IsRequired();
            entity.Property(contract => contract.ExpectedDeliverables).IsRequired();
            entity.Property(contract => contract.Requirements).HasMaxLength(2000).IsRequired();
            entity.Property(contract => contract.FreelancerProposal).HasMaxLength(4000).IsRequired();
            entity.Property(contract => contract.PaymentMethod).HasMaxLength(1000).IsRequired();
            entity.Property(contract => contract.PaymentTerms).HasMaxLength(2000).IsRequired();
            entity.Property(contract => contract.PaymentSchedule).IsRequired();
            entity.Property(contract => contract.ClientResponsibilities).HasMaxLength(2000).IsRequired();
            entity.Property(contract => contract.FreelancerResponsibilities).HasMaxLength(2000).IsRequired();
            entity.Property(contract => contract.TermsAndConditions).HasMaxLength(5000).IsRequired();
            entity.Property(contract => contract.Addendum).HasMaxLength(4000);
            entity.Property(contract => contract.RevisionRequest).HasMaxLength(2000);
            entity.Property(contract => contract.RowVersion).IsRowVersion();
            entity.HasIndex(contract => new { contract.JobRequestId, contract.Version }).IsUnique();
            entity.HasOne(contract => contract.JobRequest).WithMany(job => job.Contracts)
                .HasForeignKey(contract => contract.JobRequestId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(contract => contract.JobProposal).WithMany()
                .HasForeignKey(contract => contract.JobProposalId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CustomerProfile>().WithMany()
                .HasForeignKey(contract => contract.ClientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<FreelancerProfile>().WithMany()
                .HasForeignKey(contract => contract.FreelancerId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany()
                .HasForeignKey(contract => contract.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany()
                .HasForeignKey(contract => contract.RevisionRequestedById).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(contract => contract.ParentContract).WithMany()
                .HasForeignKey(contract => contract.ParentContractId).OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProjectContracts_Amount", "[AgreedAmount] > 0");
                table.HasCheckConstraint("CK_ProjectContracts_Version", "[Version] > 0");
                table.HasCheckConstraint("CK_ProjectContracts_Status", "[ContractStatus] BETWEEN 1 AND 7");
                table.HasCheckConstraint(
                    "CK_ProjectContracts_Accepted",
                    "[ContractStatus] NOT IN (4, 7) OR ([ClientAcceptedAtUtc] IS NOT NULL AND [FreelancerAcceptedAtUtc] IS NOT NULL)");
            });
        });

        modelBuilder.Entity<ProjectUpdate>(entity =>
        {
            entity.Property(update => update.Content).HasMaxLength(2000).IsRequired();
            entity.Property(update => update.ExternalUrl).HasMaxLength(2048);
            entity.Property(update => update.Kind).HasConversion<int>();
            entity.HasIndex(update => new { update.JobRequestId, update.CreatedAtUtc });
            entity.HasOne(update => update.JobRequest).WithMany()
                .HasForeignKey(update => update.JobRequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(update => update.Milestone).WithMany()
                .HasForeignKey(update => update.ProjectMilestoneId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(update => update.Author).WithMany()
                .HasForeignKey(update => update.AuthorUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<JobDetails>(entity =>
        {
            entity.Property(details => details.JobTitle).HasMaxLength(200).IsRequired();
            entity.Property(details => details.Description).HasMaxLength(4000).IsRequired();
            entity.Property(details => details.Requirements).HasMaxLength(4000).IsRequired();
            entity.Property(details => details.Deliverables).HasMaxLength(4000).IsRequired();
            entity.HasIndex(details => details.JobRequestId).IsUnique();
            entity.HasOne(details => details.JobRequest).WithOne()
                .HasForeignKey<JobDetails>(details => details.JobRequestId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<JobDetailsReference>(entity =>
        {
            entity.HasIndex(reference => reference.PrivateFileId).IsUnique();
            entity.HasOne(reference => reference.JobDetails).WithMany(details => details.ReferenceFiles)
                .HasForeignKey(reference => reference.JobDetailsId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(reference => reference.PrivateFile).WithMany()
                .HasForeignKey(reference => reference.PrivateFileId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProgressUpdate>(entity =>
        {
            entity.Property(update => update.Description).HasMaxLength(4000).IsRequired();
            entity.Property(update => update.Status).HasConversion<int>()
                .HasSentinel(default(ProgressUpdateStatus)).HasDefaultValue(ProgressUpdateStatus.Draft);
            entity.HasIndex(update => new { update.JobDetailsId, update.CreatedAtUtc });
            entity.HasOne(update => update.JobDetails).WithMany(details => details.ProgressUpdates)
                .HasForeignKey(update => update.JobDetailsId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(update => update.FreelancerProfile).WithMany()
                .HasForeignKey(update => update.FreelancerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(update => update.ProofFile).WithMany()
                .HasForeignKey(update => update.ProofFileId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_ProgressUpdates_Percentage", "[ProgressPercentage] BETWEEN 0 AND 100");
                table.HasCheckConstraint("CK_ProgressUpdates_Status", "[Status] IN (1, 2)");
                table.HasCheckConstraint(
                    "CK_ProgressUpdates_SubmittedAt",
                    "([Status] = 1 AND [SubmittedAtUtc] IS NULL) OR ([Status] = 2 AND [SubmittedAtUtc] IS NOT NULL)");
            });
        });

        modelBuilder.Entity<ProjectSubmission>(entity =>
        {
            entity.Property(submission => submission.Description).HasMaxLength(2000);
            entity.HasIndex(submission => new { submission.JobRequestId, submission.UploadedAtUtc });
            entity.HasOne(submission => submission.JobRequest).WithMany()
                .HasForeignKey(submission => submission.JobRequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(submission => submission.Milestone).WithMany()
                .HasForeignKey(submission => submission.ProjectMilestoneId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(submission => submission.FreelancerProfile).WithMany()
                .HasForeignKey(submission => submission.FreelancerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(submission => submission.PrivateFile).WithMany()
                .HasForeignKey(submission => submission.PrivateFileId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public class User
{
    public int Id { get; set; }
    public required string FullName { get; set; }
    public required string Email { get; set; }
    public required string NormalizedEmail { get; set; }
    public required string PasswordHash { get; set; }
    public UserRole Role { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? PhoneNumber { get; set; }
    public string? ProfilePicture { get; set; }
    public AccountStatus AccountStatus { get; set; } = AccountStatus.Active;
    public long AuthorizationVersion { get; set; }

    public FreelancerProfile? FreelancerProfile { get; set; }
    public CustomerProfile? CustomerProfile { get; set; }
    public ICollection<Message> SentMessages { get; set; } = new List<Message>();
    public ICollection<Message> ReceivedMessages { get; set; } = new List<Message>();
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
}

public enum UserRole
{
    Customer = 1,
    Freelancer = 2,
    Admin = 3,
    SuperAdmin = 4
}

public enum AccountStatus
{
    Active = 1,
    Suspended = 2
}

public class FreelancerProfile
{
    public int FreelancerId { get; set; }
    public string? Description { get; set; }
    public string? Experience { get; set; }
    public decimal? HourlyRate { get; set; }
    public bool Availability { get; set; } = true;
    public string? PortfolioUrl { get; set; }
    public decimal Rating { get; set; }
    public ExperienceLevel? ExperienceLevel { get; set; }
    public string? Languages { get; set; }
    public string? TimeZoneId { get; set; }
    public int? ResumeFileId { get; set; }

    public User User { get; set; } = null!;
    public PrivateFile? ResumeFile { get; set; }
    public ICollection<Service> Services { get; set; } = new List<Service>();
    public ICollection<Portfolio> PortfolioItems { get; set; } = new List<Portfolio>();
    public ICollection<FreelancerSkill> FreelancerSkills { get; set; } = new List<FreelancerSkill>();
    public ICollection<JobProposal> Proposals { get; set; } = new List<JobProposal>();
}

public class CustomerProfile
{
    public int CustomerId { get; set; }
    public string? CompanyName { get; set; }
    public string? BillingAddress { get; set; }
    public string? Country { get; set; }

    public User User { get; set; } = null!;
    public ICollection<Order> Orders { get; set; } = new List<Order>();
    public ICollection<Review> Reviews { get; set; } = new List<Review>();
    public ICollection<JobRequest> JobRequests { get; set; } = new List<JobRequest>();
}

public class Category
{
    public int CategoryId { get; set; }
    public required string CategoryName { get; set; }
    public string? Description { get; set; }

    public ICollection<Service> Services { get; set; } = new List<Service>();
}

public class Service
{
    public int ServiceId { get; set; }
    public int FreelancerId { get; set; }
    public int CategoryId { get; set; }
    public required string ServiceTitle { get; set; }
    public required string Description { get; set; }
    public decimal Price { get; set; }
    public int DeliveryDays { get; set; }
    public int RevisionLimit { get; set; }
    public ServiceStatus ServiceStatus { get; set; } = ServiceStatus.Active;

    public FreelancerProfile FreelancerProfile { get; set; } = null!;
    public Category Category { get; set; } = null!;
    public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();
    public ICollection<ServiceTag> ServiceTags { get; set; } = new List<ServiceTag>();
    public ICollection<ServiceImage> Images { get; set; } = new List<ServiceImage>();
}

public class ServiceImage
{
    public int ServiceImageId { get; set; }
    public int ServiceId { get; set; }
    public required string ImagePath { get; set; }
    public int DisplayOrder { get; set; }

    public Service Service { get; set; } = null!;
}

public enum ServiceStatus
{
    Active = 1,
    Inactive = 2
}

public class Order
{
    public int OrderId { get; set; }
    public int CustomerId { get; set; }
    public DateTime OrderDate { get; set; } = DateTime.UtcNow;
    public decimal TotalAmount { get; set; }
    public OrderStatus OrderStatus { get; set; } = OrderStatus.Pending;

    public CustomerProfile CustomerProfile { get; set; } = null!;
    public ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();
    public ICollection<Payment> Payments { get; set; } = new List<Payment>();
}

public enum OrderStatus
{
    Pending = 1,
    InProgress = 2,
    Completed = 3,
    Cancelled = 4
}

public class OrderItem
{
    public int OrderItemId { get; set; }
    public int OrderId { get; set; }
    public int ServiceId { get; set; }
    public int Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public string? Requirements { get; set; }
    public DateTime? DeliveryDate { get; set; }

    public Order Order { get; set; } = null!;
    public Service Service { get; set; } = null!;
    public Review? Review { get; set; }
}

public class Payment
{
    public int PaymentId { get; set; }
    public int OrderId { get; set; }
    public DateTime PaymentDate { get; set; } = DateTime.UtcNow;
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Pending;
    public required string TransactionReference { get; set; }

    public Order Order { get; set; } = null!;
}

public enum PaymentMethod
{
    CreditCard = 1,
    OnlineBanking = 2,
    EWallet = 3
}

public enum PaymentStatus
{
    Pending = 1,
    Successful = 2,
    Failed = 3,
    Refunded = 4
}

public class Review
{
    public int ReviewId { get; set; }
    public int? OrderId { get; set; }
    public int? OrderItemId { get; set; }
    public int? JobRequestId { get; set; }
    public int CustomerId { get; set; }
    public int AuthorUserId { get; set; }
    public int Rating { get; set; }
    public string Title { get; set; } = "Client review";
    public string? Comment { get; set; }
    public DateTime ReviewDate { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public bool IsHidden { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public Order? Order { get; set; }
    public OrderItem? OrderItem { get; set; }
    public JobRequest? JobRequest { get; set; }
    public CustomerProfile CustomerProfile { get; set; } = null!;
    public User Author { get; set; } = null!;
    public ICollection<ReviewModeration> Moderations { get; set; } = new List<ReviewModeration>();
}

public class Message
{
    public int MessageId { get; set; }
    public int SenderId { get; set; }
    public int ReceiverId { get; set; }
    public required string MessageContent { get; set; }
    public DateTime SentDate { get; set; } = DateTime.UtcNow;
    public bool IsRead { get; set; }

    public User Sender { get; set; } = null!;
    public User Receiver { get; set; } = null!;
}

public class Portfolio
{
    public int PortfolioId { get; set; }
    public int FreelancerId { get; set; }
    public required string ProjectTitle { get; set; }
    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public string? ProjectUrl { get; set; }
    public int? AttachmentFileId { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

    public FreelancerProfile FreelancerProfile { get; set; } = null!;
    public PrivateFile? AttachmentFile { get; set; }
}

public class PrivateFile
{
    public int PrivateFileId { get; set; }
    public int OwnerUserId { get; set; }
    public required string StorageName { get; set; }
    public required string OriginalFileName { get; set; }
    public required string ContentType { get; set; }
    public long Length { get; set; }
    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
}

public class Notification
{
    public int NotificationId { get; set; }
    public int UserId { get; set; }
    public NotificationType NotificationType { get; set; }
    public required string Title { get; set; }
    public required string Content { get; set; }
    public int? RelatedProjectId { get; set; }
    public int? RelatedOrderId { get; set; }
    public required string EventKey { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public bool IsRead { get; set; }

    public User User { get; set; } = null!;
    public JobRequest? RelatedProject { get; set; }
    public Order? RelatedOrder { get; set; }
}

public enum NotificationType
{
    Order = 1,
    Payment = 2,
    Message = 3,
    ProjectRequest = 4,
    ProjectProgress = 5,
    Deadline = 6,
    ProjectStatus = 7
}

public class FreelancerSkill
{
    public int FreelancerId { get; set; }
    public int SkillId { get; set; }

    public FreelancerProfile FreelancerProfile { get; set; } = null!;
    public Skill Skill { get; set; } = null!;
}

public class Skill
{
    public int SkillId { get; set; }
    public required string SkillName { get; set; }
    public string? Description { get; set; }

    public ICollection<FreelancerSkill> FreelancerSkills { get; set; } = new List<FreelancerSkill>();
}

public class ServiceTag
{
    public int ServiceId { get; set; }
    public int TagId { get; set; }

    public Service Service { get; set; } = null!;
    public Tag Tag { get; set; } = null!;
}

public class Tag
{
    public int TagId { get; set; }
    public required string TagName { get; set; }

    public ICollection<ServiceTag> ServiceTags { get; set; } = new List<ServiceTag>();
}

public enum JobRequestStatus
{
    Open = 1,
    Closed = 2,
    Cancelled = 3
}

public enum ExperienceLevel { Entry = 1, Intermediate = 2, Expert = 3 }

public class JobRequest
{
    public int JobRequestId { get; set; }
    public int CustomerId { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public decimal? Budget { get; set; }
    public decimal? MinimumBudget { get; set; }
    public int? CategoryId { get; set; }
    public string? RequiredSkills { get; set; }
    public int? ExpectedDays { get; set; }
    public ExperienceLevel? PreferredExperienceLevel { get; set; }
    public string? RequiredLanguages { get; set; }
    public string? RequiredTimeZoneId { get; set; }
    public bool RequireAllSkills { get; set; }
    public bool StrictBudget { get; set; }
    public bool StrictDeadline { get; set; }
    public DateTime? DeadlineUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public JobRequestStatus Status { get; set; } = JobRequestStatus.Open;
    public int? HiredFreelancerId { get; set; }
    public DateTime? HiredAtUtc { get; set; }
    public DateTime? FinalSubmittedAtUtc { get; set; }
    public DateTime? ProjectApprovedAtUtc { get; set; }
    public ProjectPaymentPlan? PaymentPlan { get; set; }

    public CustomerProfile CustomerProfile { get; set; } = null!;
    public Category? Category { get; set; }
    public FreelancerProfile? HiredFreelancer { get; set; }
    public ICollection<JobProposal> Proposals { get; set; } = new List<JobProposal>();
    public ICollection<ProjectMilestone> Milestones { get; set; } = new List<ProjectMilestone>();
    public ICollection<ProjectPayment> ProjectPayments { get; set; } = new List<ProjectPayment>();
    public ICollection<ProjectContract> Contracts { get; set; } = new List<ProjectContract>();
}

public class JobProposal
{
    public int JobProposalId { get; set; }
    public int JobRequestId { get; set; }
    public int FreelancerId { get; set; }
    public required string CoverLetter { get; set; }
    public decimal BidAmount { get; set; }
    public int EstimatedDays { get; set; }
    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;
    public JobApplicationStatus Status { get; set; } = JobApplicationStatus.Pending;
    public int? ResumeFileId { get; set; }

    public JobRequest JobRequest { get; set; } = null!;
    public FreelancerProfile FreelancerProfile { get; set; } = null!;
    public PrivateFile? ResumeFile { get; set; }
}

public enum JobApplicationStatus
{
    Pending = 1,
    Accepted = 2,
    Rejected = 3,
    Withdrawn = 4
}

public enum ProjectUpdateKind
{
    General = 1,
    MilestoneSubmitted = 2,
    RevisionRequested = 3,
    MilestoneApproved = 4
}

public class ProjectUpdate
{
    public int ProjectUpdateId { get; set; }
    public int JobRequestId { get; set; }
    public int AuthorUserId { get; set; }
    public int? ProjectMilestoneId { get; set; }
    public required string Content { get; set; }
    public string? ExternalUrl { get; set; }
    public ProjectUpdateKind Kind { get; set; } = ProjectUpdateKind.General;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public JobRequest JobRequest { get; set; } = null!;
    public ProjectMilestone? Milestone { get; set; }
    public User Author { get; set; } = null!;
}

public class ProjectSubmission
{
    public int ProjectSubmissionId { get; set; }
    public int JobRequestId { get; set; }
    public int? ProjectMilestoneId { get; set; }
    public int FreelancerId { get; set; }
    public int PrivateFileId { get; set; }
    public string? Description { get; set; }
    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;

    public JobRequest JobRequest { get; set; } = null!;
    public ProjectMilestone? Milestone { get; set; }
    public FreelancerProfile FreelancerProfile { get; set; } = null!;
    public PrivateFile PrivateFile { get; set; } = null!;
}

public enum MilestoneStatus
{
    Pending = 1,
    InProgress = 2,
    Completed = 3,
    Cancelled = 4,
    Approved = 5,
    RevisionRequested = 6
}

public enum ProjectPaymentPlan
{
    FullProject = 1,
    PerMilestone = 2
}

public class ProjectMilestone
{
    public int ProjectMilestoneId { get; set; }
    public int JobRequestId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public int SortOrder { get; set; }
    public DateTime? DueDateUtc { get; set; }
    public MilestoneStatus Status { get; set; } = MilestoneStatus.Pending;
    public string? ProgressUpdate { get; set; }
    public decimal? PaymentAmount { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public JobRequest JobRequest { get; set; } = null!;
}

public class JobDetails
{
    public int JobDetailsId { get; set; }
    public int JobRequestId { get; set; }
    public required string JobTitle { get; set; }
    public required string Description { get; set; }
    public required string Requirements { get; set; }
    public required string Deliverables { get; set; }
    public DateTime? DeadlineUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public JobRequest JobRequest { get; set; } = null!;
    public ICollection<JobDetailsReference> ReferenceFiles { get; set; } = new List<JobDetailsReference>();
    public ICollection<ProgressUpdate> ProgressUpdates { get; set; } = new List<ProgressUpdate>();
}

public class JobDetailsReference
{
    public int JobDetailsReferenceId { get; set; }
    public int JobDetailsId { get; set; }
    public int PrivateFileId { get; set; }

    public JobDetails JobDetails { get; set; } = null!;
    public PrivateFile PrivateFile { get; set; } = null!;
}

public enum ProgressUpdateStatus
{
    Draft = 1,
    Submitted = 2
}

public class ProgressUpdate
{
    public int ProgressUpdateId { get; set; }
    public int JobDetailsId { get; set; }
    public int FreelancerId { get; set; }
    public int ProgressPercentage { get; set; }
    public required string Description { get; set; }
    public int? ProofFileId { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public ProgressUpdateStatus Status { get; set; } = ProgressUpdateStatus.Draft;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public JobDetails JobDetails { get; set; } = null!;
    public FreelancerProfile FreelancerProfile { get; set; } = null!;
    public PrivateFile? ProofFile { get; set; }
}

public class ProjectPayment
{
    public int ProjectPaymentId { get; set; }
    public int JobRequestId { get; set; }
    public int? ProjectMilestoneId { get; set; }
    public int CustomerId { get; set; }
    public int FreelancerId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Pending;
    public int AttemptNumber { get; set; } = 1;
    public string? TransactionReference { get; set; }
    public DateTime PaymentDateUtc { get; set; } = DateTime.UtcNow;
    public DateTime? VerifiedAtUtc { get; set; }
    public int? VerifiedByAdminId { get; set; }

    public JobRequest JobRequest { get; set; } = null!;
    public CustomerProfile CustomerProfile { get; set; } = null!;
    public FreelancerProfile FreelancerProfile { get; set; } = null!;
}

public enum ProjectContractStatus
{
    PendingAcceptance = 1,
    WaitingForClientAcceptance = 2,
    WaitingForFreelancerAcceptance = 3,
    Active = 4,
    RevisionRequested = 5,
    Cancelled = 6,
    Completed = 7
}

public class ProjectContract
{
    public int ProjectContractId { get; set; }
    public int JobRequestId { get; set; }
    public int JobProposalId { get; set; }
    public int ClientId { get; set; }
    public int FreelancerId { get; set; }
    public int Version { get; set; }
    public int? ParentContractId { get; set; }
    public required string ClientFullName { get; set; }
    public required string ClientEmail { get; set; }
    public required string FreelancerFullName { get; set; }
    public required string FreelancerEmail { get; set; }
    public required string ProjectTitle { get; set; }
    public required string ProjectDescription { get; set; }
    public required string ScopeOfWork { get; set; }
    public required string ExpectedDeliverables { get; set; }
    public required string Requirements { get; set; }
    public required string FreelancerProposal { get; set; }
    public decimal AgreedAmount { get; set; }
    public required string PaymentMethod { get; set; }
    public required string PaymentTerms { get; set; }
    public required string PaymentSchedule { get; set; }
    public DateTime StartDateUtc { get; set; }
    public DateTime ExpectedCompletionDateUtc { get; set; }
    public DateTime DeadlineUtc { get; set; }
    public required string ClientResponsibilities { get; set; }
    public required string FreelancerResponsibilities { get; set; }
    public required string TermsAndConditions { get; set; }
    public string? Addendum { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public int CreatedByUserId { get; set; }
    public ProjectContractStatus ContractStatus { get; set; } = ProjectContractStatus.PendingAcceptance;
    public DateTime? ClientAcceptedAtUtc { get; set; }
    public DateTime? FreelancerAcceptedAtUtc { get; set; }
    public int? RevisionRequestedById { get; set; }
    public string? RevisionRequest { get; set; }
    [Timestamp]
    public byte[] RowVersion { get; set; } = null!;

    public JobRequest JobRequest { get; set; } = null!;
    public JobProposal JobProposal { get; set; } = null!;
    public ProjectContract? ParentContract { get; set; }
}

public class JobRequestFormModel : IValidatableObject
{
    [Required, StringLength(200)]
    public string Title { get; set; } = "";

    [Required, StringLength(4000)]
    public string Description { get; set; } = "";

    [Range(typeof(decimal), "0", "9999999999999999")]
    public decimal? Budget { get; set; }

    [DataType(DataType.Date)]
    public DateTime? DeadlineUtc { get; set; }

    [Range(typeof(decimal), "0", "9999999999999999")]
    public decimal? MinimumBudget { get; set; }
    [Range(1, int.MaxValue)]
    public int? CategoryId { get; set; }
    [StringLength(1000)]
    public string? RequiredSkills { get; set; }
    [Range(1, 3650)]
    public int? ExpectedDays { get; set; }
    [EnumDataType(typeof(ExperienceLevel))]
    public ExperienceLevel? PreferredExperienceLevel { get; set; }
    [StringLength(300)]
    public string? RequiredLanguages { get; set; }
    [StringLength(100)]
    public string? RequiredTimeZoneId { get; set; }
    public bool RequireAllSkills { get; set; }
    public bool StrictBudget { get; set; }
    public bool StrictDeadline { get; set; }
    [StringLength(80)]
    public string ProgressTemplateKey { get; set; } = "";
    public List<JobProgressStepFormModel> ProgressSteps { get; set; } = [];

    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever]
    public IReadOnlyList<Category> Categories { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MinimumBudget.HasValue && (!Budget.HasValue || MinimumBudget > Budget))
            yield return new("The minimum budget must not exceed the maximum budget.", [nameof(MinimumBudget)]);
        if (StrictBudget && !Budget.HasValue)
            yield return new("Enter a maximum budget to require a budget match.", [nameof(Budget)]);
        if (StrictDeadline && !DeadlineUtc.HasValue)
            yield return new("Enter a deadline to require a delivery match.", [nameof(DeadlineUtc)]);
        foreach (var (name, value) in new[] { (nameof(Budget), Budget), (nameof(MinimumBudget), MinimumBudget) })
            if (value.HasValue && decimal.Round(value.Value, 2) != value)
                yield return new("Use no more than two decimal places.", [name]);
        if (RequiredSkills?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length > 20)
            yield return new("Enter at most 20 skills, separated by commas.", [nameof(RequiredSkills)]);
        if (!string.IsNullOrWhiteSpace(RequiredTimeZoneId) && !TimeZoneInfo.TryFindSystemTimeZoneById(RequiredTimeZoneId, out _))
            yield return new("Choose a valid time zone.", [nameof(RequiredTimeZoneId)]);
        if (ProgressSteps.Count is < 1 or > 30)
            yield return new("Add between 1 and 30 job progress steps.", [nameof(ProgressSteps)]);
        if (ProgressSteps.Any(step => step.DueDateUtc.HasValue
            && step.DueDateUtc.Value.Date < DateTime.UtcNow.Date))
            yield return new("Step due dates cannot be in the past.", [nameof(ProgressSteps)]);
    }
}

public class JobProposalFormModel
{
    public int JobRequestId { get; set; }

    [Required, StringLength(4000)]
    public string CoverLetter { get; set; } = "";

    [Range(typeof(decimal), "0.01", "9999999999999999")]
    public decimal BidAmount { get; set; }

    [Range(1, 3650)]
    public int EstimatedDays { get; set; }
}

public class ProjectUpdateFormModel
{
    public int JobRequestId { get; set; }
    [Required, StringLength(2000)]
    public string Content { get; set; } = "";
    [StringLength(2048), Url]
    public string? ExternalUrl { get; set; }
}

public class ProjectSubmissionFormModel
{
    public int JobRequestId { get; set; }
    public int? ProjectMilestoneId { get; set; }
    [StringLength(2000)]
    public string? Description { get; set; }
    [Required]
    public IFormFile? File { get; set; }
}

public class JobProgressStepFormModel
{
    [Required, StringLength(200)]
    public string Title { get; set; } = "";

    [StringLength(2000)]
    public string? Description { get; set; }

    [DataType(DataType.Date)]
    public DateTime? DueDateUtc { get; set; }
}

public class JobStepPaymentAmountFormModel
{
    public int ProjectMilestoneId { get; set; }

    [Range(typeof(decimal), "0.01", "9999999999999999")]
    public decimal? PaymentAmount { get; set; }
}

public class JobStepProgressFormModel
{
    public int ProjectMilestoneId { get; set; }

    [Required, StringLength(2000)]
    public string ProgressUpdate { get; set; } = "";

    [EnumDataType(typeof(MilestoneStatus))]
    public MilestoneStatus Status { get; set; }
}

public class JobStepEditFormModel
{
    public int JobRequestId { get; set; }
    public int ProjectMilestoneId { get; set; }

    [Required, StringLength(200)]
    public string Title { get; set; } = "";

    [StringLength(2000)]
    public string? Description { get; set; }

    [DataType(DataType.Date)]
    public DateTime? DueDateUtc { get; set; }
}

public class JobStepRevisionFormModel
{
    public int ProjectMilestoneId { get; set; }

    [Required, StringLength(2000)]
    public string Description { get; set; } = "";
}

public class JobBoardViewModel
{
    public bool IsCustomer { get; set; }
    public IReadOnlyList<JobRequest> Jobs { get; set; } = [];
}

public class JobRequestDetailsViewModel
{
    public required JobRequest Job { get; set; }
    public ProjectContract? CurrentContract { get; set; }
    public bool CanProceedUnderContract { get; set; }
    public IReadOnlyList<JobProposal> Proposals { get; set; } = [];
    public JobProposal? CurrentProposal { get; set; }
    public JobProposalFormModel ProposalForm { get; set; } = new();
    public bool IsOwner { get; set; }
    public bool CanSubmitProposal { get; set; }
    public bool IsHiredFreelancer { get; set; }
    public IReadOnlyList<ProjectMilestone> Milestones { get; set; } = [];
    public decimal? AcceptedBidAmount { get; set; }
    public ProjectPaymentPlan? PaymentPlan { get; set; }
    public IReadOnlyList<ProjectPayment> ProjectPayments { get; set; } = [];
    public IReadOnlyList<ProjectUpdate> ProjectUpdates { get; set; } = [];
    public IReadOnlyList<ProjectSubmission> ProjectSubmissions { get; set; } = [];
    public IReadOnlyList<Review> ProjectReviews { get; set; } = [];
    public ProjectSubmissionFormModel ProjectSubmissionForm { get; set; } = new();
    public bool CanReviewProject { get; set; }
    public bool CanSubmitFinalProject { get; set; }
    public bool ProjectIsComplete { get; set; }
    public JobDetails? JobDetails { get; set; }
    public IReadOnlyList<ProgressUpdate> ProgressUpdates { get; set; } = [];
    public int? LatestProgressPercentage { get; set; }
    public bool CanApproveProject { get; set; }
}

public class JobStepWorkspaceViewModel
{
    public required JobRequest Job { get; set; }
    public required ProjectMilestone Step { get; set; }
    public bool IsOwner { get; set; }
    public bool IsHiredFreelancer { get; set; }
    public bool CanProceedUnderContract { get; set; }
    public IReadOnlyList<ProjectUpdate> Updates { get; set; } = [];
    public IReadOnlyList<ProjectSubmission> Submissions { get; set; } = [];
}
