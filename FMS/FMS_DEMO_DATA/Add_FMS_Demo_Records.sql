-- Run through Add-FMS-DemoRecords.ps1 so private attachments exist before the database import.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = N'FMS.DemoRecords', @LockMode = N'Exclusive',
        @LockOwner = N'Transaction', @LockTimeout = 10000;
    IF @LockResult < 0 THROW 51000, 'Could not lock the demo import.', 1;

    DECLARE @Target int = 30, @Now datetime2 = SYSUTCDATETIME();
    DECLARE @Started datetime2 = DATEADD(day, -21, @Now), @Delivered datetime2 = DATEADD(day, -7, @Now);
    DECLARE @Reviewed datetime2 = DATEADD(day, -5, @Now);
    DECLARE @PasswordHash nvarchar(500) = N'AQAAAAIAAYagAAAAEBi50qTFcGih9dASq36TDERjcFbc4v252GL+Us4SjVFTY37iad+hs7vexR2tdhkpkw==';
    DECLARE @Number TABLE (Number int PRIMARY KEY);
    INSERT @Number VALUES (1),(2),(3),(4),(5),(6),(7),(8),(9),(10),(11),(12),(13),(14),(15),
        (16),(17),(18),(19),(20),(21),(22),(23),(24),(25),(26),(27),(28),(29),(30);

    IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE NormalizedEmail = N'DEMO.FREELANCER01@FMS.LOCAL')
        THROW 51001, 'Run FMS in Development once to create the base demo accounts before importing.', 1;

    -- Fill catalogue lookups where the 20-row development seeder left a shortfall.
    DECLARE @Missing int;
    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.Categories;
    INSERT dbo.Categories (CategoryName, Description)
    SELECT TOP (@Missing) c.Name, c.Description
    FROM (VALUES (1,N'Accessibility',N'Accessible content and usability reviews.'),
        (2,N'Bookkeeping',N'Reconciliations and financial record organisation.'),
        (3,N'3D Visualisation',N'Product renders and spatial mockups.'),
        (4,N'Illustration',N'Custom artwork for print and digital projects.'),
        (5,N'Technical Writing',N'Product documentation and user guides.'),
        (6,N'Market Research',N'Customer research and competitive reviews.'),
        (7,N'Presentation Design',N'Slide design for workshops and business meetings.'),
        (8,N'Email Marketing',N'Newsletter design and campaign planning.'),
        (9,N'Audio Production',N'Editing, mixing and sound production.'),
        (10,N'Training',N'Course materials and workshop resources.')) c (SortOrder, Name, Description)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Categories x WHERE x.CategoryName = c.Name)
    ORDER BY c.SortOrder;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.Skills;
    INSERT dbo.Skills (SkillName, Description)
    SELECT TOP (@Missing) s.Name, CONCAT(s.Name, N' for freelance projects.')
    FROM (VALUES (1,N'Accessibility Auditing'),(2,N'Bookkeeping'),(3,N'Blender'),(4,N'Illustration'),
        (5,N'Technical Writing'),(6,N'Market Research'),(7,N'Slide Design'),(8,N'Email Copywriting'),
        (9,N'Audio Mixing'),(10,N'Instructional Design')) s (SortOrder, Name)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Skills x WHERE x.SkillName = s.Name)
    ORDER BY s.SortOrder;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.Tags;
    INSERT dbo.Tags (TagName)
    SELECT TOP (@Missing) t.Name
    FROM (VALUES (1,N'accessibility'),(2,N'bookkeeping'),(3,N'3d-rendering'),(4,N'illustration'),
        (5,N'documentation'),(6,N'research'),(7,N'presentations'),(8,N'email-campaign'),
        (9,N'audio-mixing'),(10,N'training')) t (SortOrder, Name)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Tags x WHERE x.TagName = t.Name)
    ORDER BY t.SortOrder;

    DECLARE @Accounts TABLE (Role int, Email nvarchar(254), FullName nvarchar(100), PRIMARY KEY (Email));
    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.CustomerProfiles;
    INSERT @Accounts
    SELECT TOP (@Missing) 1, CONCAT(N'demo.client', n.Number, N'@fms.local'), CONCAT(N'Demo Client ', n.Number)
    FROM @Number n WHERE n.Number > 20
        AND NOT EXISTS (SELECT 1 FROM dbo.Users u JOIN dbo.CustomerProfiles p ON p.CustomerId = u.UserID
            WHERE u.NormalizedEmail = CONCAT(N'DEMO.CLIENT', n.Number, N'@FMS.LOCAL'))
    ORDER BY n.Number;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.FreelancerProfiles;
    INSERT @Accounts
    SELECT TOP (@Missing) 2, CONCAT(N'demo.freelancer', n.Number, N'@fms.local'), CONCAT(N'Demo Freelancer ', n.Number)
    FROM @Number n WHERE n.Number > 20
        AND NOT EXISTS (SELECT 1 FROM dbo.Users u JOIN dbo.FreelancerProfiles p ON p.FreelancerId = u.UserID
            WHERE u.NormalizedEmail = CONCAT(N'DEMO.FREELANCER', n.Number, N'@FMS.LOCAL'))
    ORDER BY n.Number;

    INSERT dbo.Users (FullName, Email, NormalizedEmail, Password, UserRole, RegistrationDate, AccountStatus)
    SELECT a.FullName, a.Email, UPPER(a.Email), @PasswordHash, a.Role, @Started, 1
    FROM @Accounts a
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Users u WHERE u.NormalizedEmail = UPPER(a.Email));

    INSERT dbo.CustomerProfiles (CustomerId, CompanyName, BillingAddress, Country)
    SELECT u.UserID, CONCAT(a.FullName, N' Studio'), N'Kota Kinabalu, Sabah', N'Malaysia'
    FROM @Accounts a JOIN dbo.Users u ON u.NormalizedEmail = UPPER(a.Email)
    WHERE a.Role = 1 AND u.UserRole = 1
        AND NOT EXISTS (SELECT 1 FROM dbo.CustomerProfiles p WHERE p.CustomerId = u.UserID);

    INSERT dbo.FreelancerProfiles (FreelancerId, Headline, Description, Location, Experience, HourlyRate,
        Availability, ExperienceLevel, Languages, TimeZoneId)
    SELECT u.UserID, N'Digital Project Specialist', N'Demo profile for small business projects.',
        N'Kota Kinabalu, Sabah', N'3 years', 75, 1, 2, N'English, Malay', N'Asia/Kuala_Lumpur'
    FROM @Accounts a JOIN dbo.Users u ON u.NormalizedEmail = UPPER(a.Email)
    WHERE a.Role = 2 AND u.UserRole = 2
        AND NOT EXISTS (SELECT 1 FROM dbo.FreelancerProfiles p WHERE p.FreelancerId = u.UserID);

    -- Use a suspended sample staff account for seeded moderation and audit history.
    DECLARE @StaffEmail nvarchar(254) = N'demo.history@fms.local';
    IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE NormalizedEmail = UPPER(@StaffEmail))
        INSERT dbo.Users (FullName, Email, NormalizedEmail, Password, UserRole, RegistrationDate, AccountStatus)
        VALUES (N'FMS Demo Staff', @StaffEmail, UPPER(@StaffEmail), N'!', 4, @Started, 2);
    DECLARE @Staff int = (SELECT UserID FROM dbo.Users WHERE NormalizedEmail = UPPER(@StaffEmail)
        AND UserRole = 4 AND AccountStatus = 2);
    IF @Staff IS NULL THROW 51002, 'The demo staff email is already in use.', 1;

    DECLARE @Freelancers TABLE (Position int PRIMARY KEY, UserId int);
    INSERT @Freelancers SELECT ROW_NUMBER() OVER (ORDER BY u.NormalizedEmail), u.UserID
    FROM dbo.Users u JOIN dbo.FreelancerProfiles p ON p.FreelancerId = u.UserID
    WHERE u.NormalizedEmail LIKE N'DEMO.FREELANCER[0-9][0-9]@FMS.LOCAL' AND u.UserRole = 2 AND u.AccountStatus = 1;

    DECLARE @Customers TABLE (Position int PRIMARY KEY, UserId int);
    INSERT @Customers SELECT ROW_NUMBER() OVER (ORDER BY u.NormalizedEmail), u.UserID
    FROM dbo.Users u JOIN dbo.CustomerProfiles p ON p.CustomerId = u.UserID
    WHERE u.NormalizedEmail LIKE N'DEMO.CLIENT[0-9][0-9]@FMS.LOCAL' AND u.UserRole = 1 AND u.AccountStatus = 1;
    DECLARE @FreelancerCount int = (SELECT COUNT(*) FROM @Freelancers);
    DECLARE @CustomerCount int = (SELECT COUNT(*) FROM @Customers);
    IF @FreelancerCount = 0 OR @CustomerCount = 0
        THROW 51003, 'Active demo customer and freelancer profiles are required.', 1;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.Services;
    DECLARE @Category int = (SELECT CategoryId FROM dbo.Categories WHERE CategoryName = N'Web Development');
    INSERT dbo.Services (FreelancerId, CategoryId, ServiceTitle, Description, Price, DeliveryDays, ServiceStatus)
    SELECT TOP (@Missing) f.UserId, @Category, CONCAT(N'Demo website support ', n.Number),
        N'Content updates and a handover checklist for a small business website.', 200 + 10 * n.Number, 7, 1
    FROM @Number n JOIN @Freelancers f ON f.Position = 1 + (n.Number - 1) % @FreelancerCount
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Services s WHERE s.FreelancerId = f.UserId
        AND s.ServiceTitle = CONCAT(N'Demo website support ', n.Number))
    ORDER BY n.Number;

    INSERT dbo.ServicePackages (ServiceId, Tier, Title, Price, DeliveryDays, Features)
    SELECT s.ServiceId, 1, N'Basic', s.Price, s.DeliveryDays, N'Content updates and handover checklist'
    FROM dbo.Services s JOIN @Freelancers f ON f.UserId = s.FreelancerId
    WHERE s.ServiceTitle LIKE N'Demo website support %'
        AND NOT EXISTS (SELECT 1 FROM dbo.ServicePackages p WHERE p.ServiceId = s.ServiceId AND p.Tier = 1);

    DECLARE @Services TABLE (Position int PRIMARY KEY, ServiceId int, FreelancerId int, CategoryId int,
        ServiceTitle nvarchar(200), PackageId int, PackageTitle nvarchar(200), Price decimal(18,2), DeliveryDays int);
    INSERT @Services
    SELECT ROW_NUMBER() OVER (ORDER BY s.ServiceId), s.ServiceId, s.FreelancerId, s.CategoryId,
        s.ServiceTitle, p.ServicePackageId, p.Title, p.Price, p.DeliveryDays
    FROM dbo.Services s JOIN @Freelancers f ON f.UserId = s.FreelancerId
    JOIN dbo.ServicePackages p ON p.ServiceId = s.ServiceId AND p.Tier = 1
    WHERE s.ServiceStatus = 1;
    DECLARE @ServiceCount int = (SELECT COUNT(*) FROM @Services);
    IF @ServiceCount = 0 THROW 51004, 'At least one active demo service with a Basic package is required.', 1;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.ServiceImages;
    INSERT dbo.ServiceImages (ServiceId, ImagePath, DisplayOrder, MediaType)
    SELECT TOP (@Missing) s.ServiceId, N'/uploads/services/sample%201.png',
        1 + COALESCE((SELECT MAX(i.DisplayOrder) FROM dbo.ServiceImages i WHERE i.ServiceId = s.ServiceId), -1), N'image'
    FROM @Services s
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ServiceImages i WHERE i.ServiceId = s.ServiceId
        AND i.ImagePath = N'/uploads/services/sample%201.png')
    ORDER BY s.Position;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.ServiceTags;
    INSERT dbo.ServiceTags (ServiceId, TagId)
    SELECT TOP (@Missing) s.ServiceId, t.TagId
    FROM @Services s CROSS JOIN dbo.Tags t
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ServiceTags x WHERE x.ServiceId = s.ServiceId AND x.TagId = t.TagId)
    ORDER BY s.Position, t.TagId;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.FreelancerSkills;
    INSERT dbo.FreelancerSkills (FreelancerId, SkillId)
    SELECT TOP (@Missing) f.UserId, s.SkillId
    FROM @Freelancers f CROSS JOIN dbo.Skills s
    WHERE NOT EXISTS (SELECT 1 FROM dbo.FreelancerSkills x WHERE x.FreelancerId = f.UserId AND x.SkillId = s.SkillId)
    ORDER BY f.Position, s.SkillId;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.Portfolios;
    INSERT dbo.Portfolios (FreelancerId, ProjectTitle, Description, CreatedDate)
    SELECT TOP (@Missing) f.UserId, CONCAT(N'Website handover demo ', n.Number),
        N'Sample content update and site handover checklist.', @Delivered
    FROM @Number n JOIN @Freelancers f ON f.Position = 1 + (n.Number - 1) % @FreelancerCount
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Portfolios p WHERE p.FreelancerId = f.UserId
        AND p.ProjectTitle = CONCAT(N'Website handover demo ', n.Number))
    ORDER BY n.Number;

    SELECT @Missing = GREATEST(0, @Target - COUNT(*)) FROM dbo.Messages;
    INSERT dbo.Messages (SenderId, ReceiverId, MessageContent, SentDate, IsRead)
    SELECT TOP (@Missing) c.UserId, f.UserId, CONCAT(N'[FMS demo ', n.Number, N'] Thanks for sending the handover checklist.'),
        @Delivered, 1
    FROM @Number n JOIN @Customers c ON c.Position = 1 + (n.Number - 1) % @CustomerCount
    JOIN @Freelancers f ON f.Position = 1 + (n.Number - 1) % @FreelancerCount
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Messages m WHERE m.SenderId = c.UserId AND m.ReceiverId = f.UserId
        AND m.MessageContent = CONCAT(N'[FMS demo ', n.Number, N'] Thanks for sending the handover checklist.'))
    ORDER BY n.Number;

    DECLARE @i int = 1;
    WHILE @i <= @Target
    BEGIN
        DECLARE @Label nvarchar(40) = CONCAT(N'FMS Demo ', RIGHT(CONCAT(N'00', @i), 2));
        DECLARE @Title nvarchar(100) = CONCAT(@Label, N' - Website handover');
        DECLARE @Customer int = (SELECT UserId FROM @Customers WHERE Position = 1 + (@i - 1) % @CustomerCount);
        DECLARE @Service int, @Freelancer int, @ServiceCategory int, @Package int, @ServiceTitle nvarchar(200),
            @PackageTitle nvarchar(200), @Price decimal(18,2), @Days int;
        SELECT @Service = ServiceId, @Freelancer = FreelancerId, @ServiceCategory = CategoryId, @Package = PackageId,
            @ServiceTitle = ServiceTitle, @PackageTitle = PackageTitle, @Price = Price, @Days = DeliveryDays
        FROM @Services WHERE Position = 1 + (@i - 1) % @ServiceCount;

        DECLARE @Job int = (SELECT JobRequestId FROM dbo.JobRequests WHERE Title = @Title);
        IF @Job IS NOT NULL
        BEGIN
            SELECT @Customer = j.CustomerId, @Freelancer = inv.FreelancerId, @Service = inv.ServiceId,
                @Package = inv.ServicePackageId, @ServiceTitle = inv.ServiceTitle, @PackageTitle = inv.PackageTitle,
                @Price = inv.AgreedPrice, @Days = inv.DeliveryDays
            FROM dbo.JobRequests j JOIN dbo.ServiceOrderInvitations inv ON inv.JobRequestId = j.JobRequestId
            WHERE j.JobRequestId = @Job;
        END;
        IF @Job IS NULL
        BEGIN
            INSERT dbo.JobRequests (CustomerId, Title, Description, Budget, CategoryId, ExpectedDays, CreatedAtUtc,
                Status, HiredFreelancerId, HiredAtUtc, FinalSubmittedAtUtc, ProjectApprovedAtUtc, PaymentPlan)
            VALUES (@Customer, @Title, N'Demo request for website content updates and a written handover.',
                @Price, @ServiceCategory, @Days, @Started, 2, @Freelancer, @Started, @Delivered, @Reviewed, 2);
            SET @Job = CONVERT(int, SCOPE_IDENTITY());
        END;

        IF NOT EXISTS (SELECT 1 FROM dbo.ServiceOrderInvitations WHERE JobRequestId = @Job)
            INSERT dbo.ServiceOrderInvitations (JobRequestId, ServiceId, ServicePackageId, FreelancerId,
                ServiceTitle, PackageTitle, AgreedPrice, DeliveryDays, Status, CreatedAtUtc, RespondedAtUtc)
            VALUES (@Job, @Service, @Package, @Freelancer, @ServiceTitle, @PackageTitle, @Price, @Days, 2, @Started, @Started);

        DECLARE @Proposal int = (SELECT JobProposalId FROM dbo.JobProposals WHERE JobRequestId = @Job AND FreelancerId = @Freelancer);
        IF @Proposal IS NULL
        BEGIN
            INSERT dbo.JobProposals (JobRequestId, FreelancerId, CoverLetter, BidAmount, EstimatedDays, SubmittedAtUtc, Status)
            VALUES (@Job, @Freelancer, N'I will update the content and provide a handover checklist.', @Price, @Days, @Started, 2);
            SET @Proposal = CONVERT(int, SCOPE_IDENTITY());
        END;

        IF NOT EXISTS (SELECT 1 FROM dbo.ProjectContracts WHERE JobRequestId = @Job AND Version = 1)
            INSERT dbo.ProjectContracts (JobRequestId, JobProposalId, ClientId, FreelancerId, Version,
                ClientFullName, ClientEmail, FreelancerFullName, FreelancerEmail, ProjectTitle, ProjectDescription,
                ScopeOfWork, ExpectedDeliverables, Requirements, FreelancerProposal, AgreedAmount, PaymentMethod,
                PaymentTerms, PaymentSchedule, StartDateUtc, ExpectedCompletionDateUtc, DeadlineUtc,
                ClientResponsibilities, FreelancerResponsibilities, TermsAndConditions, CreatedAtUtc, CreatedByUserId,
                ContractStatus, ClientAcceptedAtUtc, FreelancerAcceptedAtUtc)
            SELECT @Job, @Proposal, @Customer, @Freelancer, 1, c.FullName, c.Email, f.FullName, f.Email, @Title,
                N'Website content refresh and transfer.', N'Update site text and verify links.',
                N'Revised pages and a handover checklist.', N'Use the supplied copy and test key links.',
                N'Update the site and document all changes.', @Price, N'DuitNow QR', N'Demo payment at completion.',
                N'One milestone payment.', @Started, @Delivered, @Delivered, N'Provide the revised copy.',
                N'Deliver and document the changes.', N'Sample agreement for local development.',
                @Started, @Freelancer, 7, @Started, @Started
            FROM dbo.Users c CROSS JOIN dbo.Users f WHERE c.UserID = @Customer AND f.UserID = @Freelancer;

        DECLARE @Milestone int = (SELECT ProjectMilestoneId FROM dbo.ProjectMilestones
            WHERE JobRequestId = @Job AND Title = N'Content refresh and handover');
        IF @Milestone IS NULL
        BEGIN
            INSERT dbo.ProjectMilestones (JobRequestId, Title, Description, SortOrder, DueDateUtc, Status,
                PaymentAmount, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@Job, N'Content refresh and handover', N'Update the site and deliver the checklist.',
                1, @Delivered, 5, @Price, @Started, @Reviewed);
            SET @Milestone = CONVERT(int, SCOPE_IDENTITY());
        END;

        DECLARE @Reference nvarchar(100) = CONCAT(N'FMS-DEMO-PROJECT-', @i);
        IF NOT EXISTS (SELECT 1 FROM dbo.ProjectPayments WHERE JobRequestId = @Job
            AND ProjectMilestoneId = @Milestone AND AttemptNumber = 1)
            INSERT dbo.ProjectPayments (JobRequestId, ProjectMilestoneId, CustomerId, FreelancerId, Amount,
                PaymentMethod, PaymentStatus, AttemptNumber, TransactionReference, PaymentDateUtc, VerifiedAtUtc, VerifiedByAdminId)
            VALUES (@Job, @Milestone, @Customer, @Freelancer, @Price, 5, 2, 1, @Reference, @Reviewed, @Reviewed, @Staff);

        IF NOT EXISTS (SELECT 1 FROM dbo.ProjectUpdates WHERE JobRequestId = @Job AND ProjectMilestoneId = @Milestone AND Kind = 4)
            INSERT dbo.ProjectUpdates (JobRequestId, AuthorUserId, ProjectMilestoneId, Content, Kind, CreatedAtUtc)
            VALUES (@Job, @Customer, @Milestone, N'The revised pages and handover checklist were approved.', 4, @Reviewed);

        DECLARE @Details int = (SELECT JobDetailsId FROM dbo.JobDetails WHERE JobRequestId = @Job);
        IF @Details IS NULL
        BEGIN
            INSERT dbo.JobDetails (JobRequestId, JobTitle, Description, Requirements, Deliverables, DeadlineUtc,
                CreatedAtUtc, UpdatedAtUtc)
            VALUES (@Job, @Title, N'Website handover project.', N'Use the supplied copy and verify key links.',
                N'Revised pages and a checklist.', @Delivered, @Started, @Delivered);
            SET @Details = CONVERT(int, SCOPE_IDENTITY());
        END;

        -- Match the ASCII payload and SHA-256 filenames created by the PowerShell runner.
        DECLARE @Files TABLE (Kind varchar(20) PRIMARY KEY, OwnerId int, StorageName varchar(64), FileName varchar(100), Size int);
        DELETE FROM @Files;
        INSERT @Files
        SELECT f.Kind, f.OwnerId, LOWER(CONVERT(varchar(64), HASHBYTES('SHA2_256', p.Payload), 2)),
            CONCAT('fms-demo-', @i, '-', f.Kind, '.txt'), DATALENGTH(p.Payload)
        FROM (VALUES ('profile', @Freelancer), ('brief', @Customer), ('proposal', @Freelancer),
            ('reference', @Customer), ('delivery', @Freelancer)) f (Kind, OwnerId)
        CROSS APPLY (VALUES (CONCAT('FMS demo project ', @i, ' - ', f.Kind, '.'))) p (Payload);

        INSERT dbo.PrivateFiles (OwnerUserId, StorageName, OriginalFileName, ContentType, Length, UploadedAtUtc)
        SELECT f.OwnerId, f.StorageName, f.FileName, N'text/plain', f.Size, @Started
        FROM @Files f WHERE NOT EXISTS (SELECT 1 FROM dbo.PrivateFiles p WHERE p.StorageName = f.StorageName);

        DECLARE @ProfileFile int, @BriefFile int, @ProposalFile int, @ReferenceFile int, @DeliveryFile int;
        SELECT @ProfileFile = MAX(CASE WHEN f.Kind = 'profile' THEN p.PrivateFileId ELSE 0 END),
            @BriefFile = MAX(CASE WHEN f.Kind = 'brief' THEN p.PrivateFileId ELSE 0 END),
            @ProposalFile = MAX(CASE WHEN f.Kind = 'proposal' THEN p.PrivateFileId ELSE 0 END),
            @ReferenceFile = MAX(CASE WHEN f.Kind = 'reference' THEN p.PrivateFileId ELSE 0 END),
            @DeliveryFile = MAX(CASE WHEN f.Kind = 'delivery' THEN p.PrivateFileId ELSE 0 END)
        FROM @Files f JOIN dbo.PrivateFiles p ON p.StorageName = f.StorageName;

        IF NOT EXISTS (SELECT 1 FROM dbo.FreelancerProfileAttachments WHERE PrivateFileId = @ProfileFile)
            INSERT dbo.FreelancerProfileAttachments (FreelancerId, PrivateFileId, UploadedAtUtc)
            VALUES (@Freelancer, @ProfileFile, @Started);
        IF NOT EXISTS (SELECT 1 FROM dbo.JobRequestAttachments WHERE PrivateFileId = @BriefFile)
            INSERT dbo.JobRequestAttachments (JobRequestId, PrivateFileId) VALUES (@Job, @BriefFile);
        IF NOT EXISTS (SELECT 1 FROM dbo.JobProposalAttachments WHERE PrivateFileId = @ProposalFile)
            INSERT dbo.JobProposalAttachments (JobProposalId, PrivateFileId) VALUES (@Proposal, @ProposalFile);
        IF NOT EXISTS (SELECT 1 FROM dbo.JobDetailsReferences WHERE PrivateFileId = @ReferenceFile)
            INSERT dbo.JobDetailsReferences (JobDetailsId, PrivateFileId) VALUES (@Details, @ReferenceFile);
        IF NOT EXISTS (SELECT 1 FROM dbo.ProjectSubmissions WHERE JobRequestId = @Job AND PrivateFileId = @DeliveryFile)
            INSERT dbo.ProjectSubmissions (JobRequestId, ProjectMilestoneId, FreelancerId, PrivateFileId, Description, UploadedAtUtc)
            VALUES (@Job, @Milestone, @Freelancer, @DeliveryFile, N'Demo handover checklist submitted for review.', @Delivered);
        IF NOT EXISTS (SELECT 1 FROM dbo.ProgressUpdates WHERE JobDetailsId = @Details AND ProofFileId = @DeliveryFile)
            INSERT dbo.ProgressUpdates (JobDetailsId, FreelancerId, ProgressPercentage, Description, ProofFileId,
                SubmittedAtUtc, Status, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@Details, @Freelancer, 100, N'Content updates and link checks are complete.',
                @DeliveryFile, @Delivered, 2, @Delivered, @Delivered);

        SET @Reference = CONCAT(N'FMS-DEMO-ORDER-', @i);
        DECLARE @Order int = (SELECT OrderId FROM dbo.Payments WHERE TransactionReference = @Reference);
        IF @Order IS NULL
        BEGIN
            INSERT dbo.Orders (CustomerId, OrderDate, TotalAmount, OrderStatus) VALUES (@Customer, @Started, @Price, 3);
            SET @Order = CONVERT(int, SCOPE_IDENTITY());
            INSERT dbo.Payments (OrderId, PaymentDate, Amount, PaymentMethod, PaymentStatus, TransactionReference)
            VALUES (@Order, @Started, @Price, 2, 2, @Reference);
        END;

        DECLARE @Item int = (SELECT OrderItemId FROM dbo.OrderItems WHERE OrderId = @Order AND ServiceId = @Service);
        IF @Item IS NULL
        BEGIN
            INSERT dbo.OrderItems (OrderId, ServiceId, Quantity, UnitPrice, Requirements, DeliveryDate)
            VALUES (@Order, @Service, 1, @Price, N'Send the updated website copy and a brief handover note.', @Delivered);
            SET @Item = CONVERT(int, SCOPE_IDENTITY());
        END;

        DECLARE @Review int = (SELECT ReviewId FROM dbo.Reviews WHERE OrderItemId = @Item AND DeletedAtUtc IS NULL);
        IF @Review IS NULL
        BEGIN
            INSERT dbo.Reviews (OrderId, OrderItemId, CustomerId, AuthorUserId, Rating, Title, Comment, ReviewDate, IsHidden)
            VALUES (@Order, @Item, @Customer, @Customer, 4 + @i % 2, @Label,
                N'Clear communication and a helpful checklist at delivery.', @Reviewed, 0);
            SET @Review = CONVERT(int, SCOPE_IDENTITY());
        END;

        IF NOT EXISTS (SELECT 1 FROM dbo.ReviewModerations WHERE ReviewId = @Review AND AdminId = @Staff)
            INSERT dbo.ReviewModerations (ReviewId, AdminId, Hidden, Reason, ModeratedAtUtc)
            VALUES (@Review, @Staff, 0, N'Demo moderation review completed.', @Now);

        DECLARE @Subject nvarchar(100) = CONCAT(@Label, N' - Finding project files');
        DECLARE @Enquiry int = (SELECT CustomerEnquiryId FROM dbo.CustomerEnquiries WHERE Subject = @Subject);
        IF @Enquiry IS NULL AND ((SELECT COUNT(*) FROM dbo.CustomerEnquiries) < @Target
            OR (SELECT COUNT(*) FROM dbo.EnquiryReplies) < @Target)
        BEGIN
            INSERT dbo.CustomerEnquiries (CustomerId, Subject, Description, Category, Priority, Status, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@Customer, @Subject, N'Where do I download the final handover files?', 3, 2, 3, @Delivered, @Reviewed);
            SET @Enquiry = CONVERT(int, SCOPE_IDENTITY());
        END;
        IF @Enquiry IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.EnquiryReplies WHERE CustomerEnquiryId = @Enquiry AND AuthorId = @Staff)
            INSERT dbo.EnquiryReplies (CustomerEnquiryId, AuthorId, Content, IsStaffReply, CreatedAtUtc)
            VALUES (@Enquiry, @Staff, N'Open the project workspace and select the final submission.', 1, @Reviewed);

        DECLARE @Reason nvarchar(100) = CONCAT(@Label, N' - Sample account reactivation');
        IF NOT EXISTS (SELECT 1 FROM dbo.AccountAudits WHERE ActorUserId = @Staff AND Reason = @Reason)
            INSERT dbo.AccountAudits (ActorUserId, TargetUserId, Action, PreviousRole, NewRole, PreviousStatus,
                NewStatus, Reason, OccurredAtUtc)
            VALUES (@Staff, @Customer, N'StatusChanged', 1, 1, 2, 1, @Reason, @Started);

        DECLARE @EventKey nvarchar(100) = CONCAT(N'fms-demo-completed-project-', @i);
        IF (SELECT COUNT(*) FROM dbo.Notifications) < @Target
            AND NOT EXISTS (SELECT 1 FROM dbo.Notifications WHERE EventKey = @EventKey)
            INSERT dbo.Notifications (UserId, NotificationType, Content, CreatedDate, IsRead, Title, RelatedProjectId, EventKey)
            VALUES (@Freelancer, 7, N'The client approved the demo handover.', @Reviewed, 1, @Label, @Job, @EventKey);

        SET @i += 1;
    END;

    CREATE TABLE #Counts (TableName sysname PRIMARY KEY, RecordCount bigint NOT NULL);
    DECLARE @CountSql nvarchar(max);
    SELECT @CountSql = STRING_AGG(CONVERT(nvarchar(max), N'INSERT #Counts SELECT N' + QUOTENAME(t.name, '''') +
        N', COUNT_BIG(*) FROM dbo.' + QUOTENAME(t.name) + N';'), CHAR(10))
    FROM sys.tables t WHERE t.schema_id = SCHEMA_ID(N'dbo') AND t.name <> N'__EFMigrationsHistory';
    EXEC sys.sp_executesql @CountSql;
    SELECT TableName, RecordCount FROM #Counts ORDER BY TableName;
    IF EXISTS (SELECT 1 FROM #Counts WHERE RecordCount < @Target)
        THROW 51005, 'At least one FMS application table has fewer than 30 rows. The import was rolled back.', 1;

    IF $(Commit) = 1
        COMMIT TRANSACTION;
    ELSE
        ROLLBACK TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
