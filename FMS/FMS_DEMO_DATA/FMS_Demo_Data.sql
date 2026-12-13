/*
  FMS DEMO DATA IMPORT
  Target: the FMS SQL Server database after EF Core migrations have been applied.
  Safe to run more than once: inserts missing demo rows only; does not delete or overwrite existing records.
  Demo password for newly inserted accounts: Demo@12345
  IMPORTANT: development/demo use only. Do not deploy this dataset to production.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.Users', N'U') IS NULL OR OBJECT_ID(N'dbo.JobRequests', N'U') IS NULL
    THROW 51000, 'FMS tables were not found. Start the FMS project once so EF Core migrations create the database schema, then run this script in that database.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @PasswordHash nvarchar(500) = N'AQAAAAIAAYagAAAAEBi50qTFcGih9dASq36TDERjcFbc4v252GL+Us4SjVFTY37iad+hs7vexR2tdhkpkw==';
    DECLARE @Now datetime2(7) = SYSUTCDATETIME();
    DECLARE @Today date = CONVERT(date, @Now);

    DECLARE @Freelancers TABLE (
        FreelancerNo int PRIMARY KEY, FullName nvarchar(100), Email nvarchar(254), Phone nvarchar(32),
        Headline nvarchar(160), Description nvarchar(4000), Location nvarchar(160), Experience nvarchar(2000),
        HourlyRate decimal(18,2), ExperienceLevel int, Languages nvarchar(300)
    );
    INSERT INTO @Freelancers VALUES
        (1, N'Aidan Tan', N'demo.freelancer01@fms.local', N'+60123456001', N'Full-stack Web Developer', N'I build responsive business websites and web applications with clean, maintainable code.', N'Kota Kinabalu, Sabah', N'3-5 years', 450.00, 2, N'English, Malay'),
        (2, N'Nur Aisyah Rahman', N'demo.freelancer02@fms.local', N'+60123456002', N'Graphic Designer', N'I create memorable brand identities, marketing visuals and polished social media designs.', N'Kota Kinabalu, Sabah', N'3 years', 380.00, 2, N'English, Malay'),
        (3, N'Daniel Lim', N'demo.freelancer03@fms.local', N'+60123456003', N'Content Writer & SEO Specialist', N'I write clear, reader-friendly website content and SEO articles for growing businesses.', N'Penampang, Sabah', N'4 years', 320.00, 2, N'English, Malay, Mandarin'),
        (4, N'Mei Ling Wong', N'demo.freelancer04@fms.local', N'+60123456004', N'UI/UX Designer', N'I turn product ideas into intuitive user journeys, wireframes and modern interfaces.', N'Kota Kinabalu, Sabah', N'5 years', 520.00, 3, N'English, Mandarin'),
        (5, N'Amir Hakim', N'demo.freelancer05@fms.local', N'+60123456005', N'Digital Marketing Executive', N'I plan practical digital campaigns and social media content for small businesses.', N'Putatan, Sabah', N'3 years', 400.00, 2, N'English, Malay'),
        (6, N'Sofia Lee', N'demo.freelancer06@fms.local', N'+60123456006', N'Mobile App Developer', N'I develop useful cross-platform mobile experiences with clear navigation and reliable features.', N'Kota Kinabalu, Sabah', N'4 years', 600.00, 2, N'English, Mandarin'),
        (7, N'Jason Chua', N'demo.freelancer07@fms.local', N'+60123456007', N'Video Editor', N'I edit promotional videos, short-form reels and event highlights with engaging pacing.', N'Inanam, Sabah', N'3 years', 350.00, 2, N'English, Malay'),
        (8, N'Farah Nadia', N'demo.freelancer08@fms.local', N'+60123456008', N'Product Photographer', N'I create clean product photos and consistent visual assets for online shops.', N'Kota Kinabalu, Sabah', N'4 years', 420.00, 2, N'English, Malay'),
        (9, N'Ethan Wong', N'demo.freelancer09@fms.local', N'+60123456009', N'Data Analyst', N'I transform spreadsheets and raw datasets into understandable reports and dashboards.', N'Kota Kinabalu, Sabah', N'2 years', 480.00, 2, N'English, Mandarin'),
        (10, N'Priya Nair', N'demo.freelancer10@fms.local', N'+60123456010', N'Malay-English Translator', N'I provide careful Malay-English translation with consistent terminology and natural tone.', N'Kota Kinabalu, Sabah', N'6 years', 300.00, 3, N'English, Malay'),
        (11, N'Ryan Goh', N'demo.freelancer11@fms.local', N'+60123456011', N'WordPress Developer', N'I set up and customise WordPress websites for service providers and local brands.', N'Likas, Sabah', N'4 years', 430.00, 2, N'English, Malay'),
        (12, N'Hannah Chong', N'demo.freelancer12@fms.local', N'+60123456012', N'Virtual Assistant', N'I help businesses organise schedules, research information and keep routine tasks on track.', N'Kota Kinabalu, Sabah', N'3 years', 240.00, 2, N'English, Mandarin'),
        (13, N'Irfan Zulkifli', N'demo.freelancer13@fms.local', N'+60123456013', N'Cybersecurity Analyst', N'I review basic security configurations and prepare practical security improvement reports.', N'Kota Kinabalu, Sabah', N'5 years', 650.00, 3, N'English, Malay'),
        (14, N'Chloe Tan', N'demo.freelancer14@fms.local', N'+60123456014', N'Audio & Podcast Editor', N'I clean dialogue, balance audio and prepare polished podcast episodes.', N'Kota Kinabalu, Sabah', N'2 years', 280.00, 1, N'English, Mandarin'),
        (15, N'Marcus Lee', N'demo.freelancer15@fms.local', N'+60123456015', N'E-commerce Specialist', N'I organise product catalogues and help configure online shop experiences.', N'Kota Kinabalu, Sabah', N'4 years', 500.00, 2, N'English, Malay'),
        (16, N'Nurul Iman', N'demo.freelancer16@fms.local', N'+60123456016', N'Software QA Tester', N'I prepare test cases, reproduce bugs and document clear quality assurance findings.', N'Kota Kinabalu, Sabah', N'3 years', 330.00, 2, N'English, Malay'),
        (17, N'Oliver Tan', N'demo.freelancer17@fms.local', N'+60123456017', N'Database Developer', N'I design relational databases and write SQL queries for everyday business systems.', N'Kota Kinabalu, Sabah', N'4 years', 560.00, 2, N'English, Mandarin'),
        (18, N'Bella Fernandez', N'demo.freelancer18@fms.local', N'+60123456018', N'Social Media Designer', N'I produce consistent social media templates and campaign visuals for brands.', N'Kota Kinabalu, Sabah', N'3 years', 360.00, 2, N'English, Malay'),
        (19, N'Harith Iskandar', N'demo.freelancer19@fms.local', N'+60123456019', N'IT Support Specialist', N'I troubleshoot desktop issues, configure devices and prepare easy-to-follow support notes.', N'Kota Kinabalu, Sabah', N'5 years', 290.00, 3, N'English, Malay'),
        (20, N'Grace Ong', N'demo.freelancer20@fms.local', N'+60123456020', N'Cloud Deployment Engineer', N'I help deploy web applications and configure secure cloud hosting environments.', N'Kota Kinabalu, Sabah', N'4 years', 620.00, 2, N'English, Mandarin');

    DECLARE @Customers TABLE (
        CustomerNo int PRIMARY KEY, FullName nvarchar(100), Email nvarchar(254), Phone nvarchar(32),
        CompanyName nvarchar(200), BillingAddress nvarchar(1000)
    );
    INSERT INTO @Customers VALUES
        (1, N'Luna Cafe', N'demo.client01@fms.local', N'+60134444001', N'Luna Cafe Sdn Bhd', N'Gaya Street, Kota Kinabalu, Sabah, Malaysia'),
        (2, N'Borneo Fit', N'demo.client02@fms.local', N'+60134444002', N'Borneo Fit Studio', N'Luyang, Kota Kinabalu, Sabah, Malaysia'),
        (3, N'Northstar Education', N'demo.client03@fms.local', N'+60134444003', N'Northstar Education Centre', N'Likas, Kota Kinabalu, Sabah, Malaysia'),
        (4, N'Seaside Homestay', N'demo.client04@fms.local', N'+60134444004', N'Seaside Homestay', N'Tanjung Aru, Kota Kinabalu, Sabah, Malaysia'),
        (5, N'Kita Organics', N'demo.client05@fms.local', N'+60134444005', N'Kita Organics', N'Penampang, Sabah, Malaysia'),
        (6, N'Pandan Bakery', N'demo.client06@fms.local', N'+60134444006', N'Pandan Bakery', N'Inanam, Kota Kinabalu, Sabah, Malaysia'),
        (7, N'Sabah Trails', N'demo.client07@fms.local', N'+60134444007', N'Sabah Trails Travel', N'Kota Kinabalu, Sabah, Malaysia'),
        (8, N'Pixel Stationery', N'demo.client08@fms.local', N'+60134444008', N'Pixel Stationery', N'Kota Kinabalu, Sabah, Malaysia'),
        (9, N'Urban Living', N'demo.client09@fms.local', N'+60134444009', N'Urban Living Decor', N'Likas, Kota Kinabalu, Sabah, Malaysia'),
        (10, N'Bright Dental', N'demo.client10@fms.local', N'+60134444010', N'Bright Dental Clinic', N'Kota Kinabalu, Sabah, Malaysia'),
        (11, N'Cedar Consulting', N'demo.client11@fms.local', N'+60134444011', N'Cedar Consulting', N'Kota Kinabalu, Sabah, Malaysia'),
        (12, N'Ocean Mart', N'demo.client12@fms.local', N'+60134444012', N'Ocean Mart Online', N'Menggatal, Sabah, Malaysia'),
        (13, N'Kota Events', N'demo.client13@fms.local', N'+60134444013', N'Kota Events', N'Kota Kinabalu, Sabah, Malaysia'),
        (14, N'LearnLab', N'demo.client14@fms.local', N'+60134444014', N'LearnLab Tuition', N'Penampang, Sabah, Malaysia'),
        (15, N'Borneo Pet Care', N'demo.client15@fms.local', N'+60134444015', N'Borneo Pet Care', N'Kota Kinabalu, Sabah, Malaysia'),
        (16, N'Green Leaf', N'demo.client16@fms.local', N'+60134444016', N'Green Leaf Grocer', N'Kota Kinabalu, Sabah, Malaysia'),
        (17, N'Craft & Co', N'demo.client17@fms.local', N'+60134444017', N'Craft & Co Studio', N'Kota Kinabalu, Sabah, Malaysia'),
        (18, N'Skyline Property', N'demo.client18@fms.local', N'+60134444018', N'Skyline Property Group', N'Kota Kinabalu, Sabah, Malaysia'),
        (19, N'Wellness Hub', N'demo.client19@fms.local', N'+60134444019', N'Wellness Hub', N'Luyang, Kota Kinabalu, Sabah, Malaysia'),
        (20, N'Borneo Tech', N'demo.client20@fms.local', N'+60134444020', N'Borneo Tech Supplies', N'Kota Kinabalu, Sabah, Malaysia');

    /* User rows are created only when the demo email does not exist. Existing credentials are never overwritten. */
    INSERT INTO dbo.Users (FullName, Email, NormalizedEmail, [Password], UserRole, RegistrationDate, PhoneNumber, ProfilePicture, AccountStatus, AuthorizationVersion)
    SELECT f.FullName, f.Email, UPPER(f.Email), @PasswordHash, 2, DATEADD(day, -f.FreelancerNo * 3, @Now), f.Phone, NULL, 1, 0
    FROM @Freelancers AS f
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Users u WHERE u.NormalizedEmail = UPPER(f.Email));

    INSERT INTO dbo.Users (FullName, Email, NormalizedEmail, [Password], UserRole, RegistrationDate, PhoneNumber, ProfilePicture, AccountStatus, AuthorizationVersion)
    SELECT c.FullName, c.Email, UPPER(c.Email), @PasswordHash, 1, DATEADD(day, -c.CustomerNo * 2, @Now), c.Phone, NULL, 1, 0
    FROM @Customers AS c
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Users u WHERE u.NormalizedEmail = UPPER(c.Email));

    DECLARE @FreelancerIds TABLE (FreelancerNo int PRIMARY KEY, UserId int NOT NULL);
    INSERT INTO @FreelancerIds SELECT f.FreelancerNo, u.UserID FROM @Freelancers f JOIN dbo.Users u ON u.NormalizedEmail = UPPER(f.Email);
    DECLARE @CustomerIds TABLE (CustomerNo int PRIMARY KEY, UserId int NOT NULL);
    INSERT INTO @CustomerIds SELECT c.CustomerNo, u.UserID FROM @Customers c JOIN dbo.Users u ON u.NormalizedEmail = UPPER(c.Email);

    INSERT INTO dbo.FreelancerProfiles (FreelancerId, Description, Headline, Location, Experience, HourlyRate, Availability, Rating, ExperienceLevel, Languages, TimeZoneId, ResumeIsPublic)
    SELECT ids.UserId, f.Description, f.Headline, f.Location, f.Experience, f.HourlyRate, 1, 0, f.ExperienceLevel, f.Languages, N'Asia/Kuala_Lumpur', 1
    FROM @Freelancers f JOIN @FreelancerIds ids ON ids.FreelancerNo = f.FreelancerNo
    WHERE NOT EXISTS (SELECT 1 FROM dbo.FreelancerProfiles p WHERE p.FreelancerId = ids.UserId);

    INSERT INTO dbo.CustomerProfiles (CustomerId, CompanyName, BillingAddress, Country)
    SELECT ids.UserId, c.CompanyName, c.BillingAddress, N'Malaysia'
    FROM @Customers c JOIN @CustomerIds ids ON ids.CustomerNo = c.CustomerNo
    WHERE NOT EXISTS (SELECT 1 FROM dbo.CustomerProfiles p WHERE p.CustomerId = ids.UserId);

    DECLARE @CategoryData TABLE (CategoryName nvarchar(120) PRIMARY KEY, Description nvarchar(1000));
    INSERT INTO @CategoryData VALUES
        (N'Graphic Design', N'Brand identity, logos, illustration and visual communication.'),
        (N'Web Development', N'Business websites, web applications and frontend/backend development.'),
        (N'Writing', N'Copywriting, editing, articles and website content.'),
        (N'Video & Animation', N'Video editing, motion graphics and animation.'),
        (N'Digital Marketing', N'Social media, advertising and online growth campaigns.'),
        (N'Business', N'Business support, consulting and administration.'),
        (N'Mobile App Development', N'Android, iOS and cross-platform mobile apps.'),
        (N'UI/UX Design', N'User research, wireframes and interface design.'),
        (N'Photography', N'Product, portrait and event photography.'),
        (N'Translation', N'Malay, English and multilingual translation.'),
        (N'Data Analysis', N'Data cleaning, reporting and visual analytics.'),
        (N'SEO', N'Technical SEO, keyword research and on-page optimisation.'),
        (N'Virtual Assistance', N'Scheduling, research and administrative support.'),
        (N'音频制作', N'Audio editing, podcast cleanup and sound production.'),
        (N'E-commerce', N'Online stores, product listings and checkout setup.'),
        (N'Cybersecurity', N'Security reviews, hardening and awareness materials.'),
        (N'Database Development', N'Database design, SQL and reporting queries.'),
        (N'Software Testing', N'Manual testing, test cases and quality assurance.'),
        (N'IT Support', N'Troubleshooting, setup and end-user support.'),
        (N'Cloud Computing', N'Cloud deployment, hosting and infrastructure setup.');
    INSERT INTO dbo.Categories (CategoryName, Description)
    SELECT c.CategoryName, c.Description FROM @CategoryData c
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Categories existing WHERE existing.CategoryName = c.CategoryName);

    DECLARE @SkillData TABLE (SkillName nvarchar(120) PRIMARY KEY, Description nvarchar(1000));
    INSERT INTO @SkillData VALUES
        (N'HTML', N'Semantic markup and accessible page structure.'),
        (N'CSS', N'Responsive styling and layout systems.'),
        (N'JavaScript', N'Client-side interactions and validation.'),
        (N'C#', N'C# application development.'),
        (N'ASP.NET Core', N'ASP.NET Core MVC and web application development.'),
        (N'SQL', N'Relational database design and SQL queries.'),
        (N'Python', N'Scripting and data processing.'),
        (N'Java', N'Object-oriented programming and application basics.'),
        (N'Figma', N'Wireframes and interface prototypes.'),
        (N'Photoshop', N'Image editing and compositing.'),
        (N'Illustrator', N'Vector graphics and logo artwork.'),
        (N'Copywriting', N'Marketing and website copy.'),
        (N'SEO', N'Search optimisation and keyword research.'),
        (N'Social Media', N'Social media planning and publishing.'),
        (N'Video Editing', N'Video timelines, transitions and export.'),
        (N'WordPress', N'WordPress setup and customisation.'),
        (N'React', N'Component-based frontend development.'),
        (N'UI Design', N'Interface layout and design systems.'),
        (N'Data Analysis', N'Data cleaning and dashboard reporting.'),
        (N'Testing', N'Software test planning and defect reporting.');
    INSERT INTO dbo.Skills (SkillName, Description)
    SELECT s.SkillName, s.Description FROM @SkillData s
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Skills existing WHERE existing.SkillName = s.SkillName);

    DECLARE @TagData TABLE (TagName nvarchar(80) PRIMARY KEY);
    INSERT INTO @TagData VALUES
        (N'responsive'),
        (N'modern'),
        (N'creative'),
        (N'professional'),
        (N'fast-delivery'),
        (N'business'),
        (N'branding'),
        (N'website'),
        (N'mobile'),
        (N'marketing'),
        (N'content'),
        (N'design'),
        (N'development'),
        (N'support'),
        (N'custom'),
        (N'SEO'),
        (N'ecommerce'),
        (N'database'),
        (N'video'),
        (N'social');
    INSERT INTO dbo.Tags (TagName)
    SELECT t.TagName FROM @TagData t
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Tags existing WHERE existing.TagName = t.TagName);

    DECLARE @CategoryIds TABLE (CategoryName nvarchar(120) PRIMARY KEY, CategoryId int NOT NULL);
    INSERT INTO @CategoryIds SELECT d.CategoryName, c.CategoryId FROM @CategoryData d JOIN dbo.Categories c ON c.CategoryName = d.CategoryName;
    DECLARE @SkillIds TABLE (SkillName nvarchar(120) PRIMARY KEY, SkillId int NOT NULL);
    INSERT INTO @SkillIds SELECT d.SkillName, s.SkillId FROM @SkillData d JOIN dbo.Skills s ON s.SkillName = d.SkillName;
    DECLARE @TagIds TABLE (TagName nvarchar(80) PRIMARY KEY, TagId int NOT NULL);
    INSERT INTO @TagIds SELECT d.TagName, t.TagId FROM @TagData d JOIN dbo.Tags t ON t.TagName = d.TagName;

    DECLARE @ServiceData TABLE (
        FreelancerNo int PRIMARY KEY, CategoryName nvarchar(120), ServiceTitle nvarchar(200), Description nvarchar(5000),
        Subcategory nvarchar(120), Price decimal(18,2), DeliveryDays int
    );
    INSERT INTO @ServiceData VALUES
        (1, N'Web Development', N'Responsive Business Website', N'I will build a responsive business website with clear navigation, contact details and a mobile-friendly layout.', N'Business Website', 350, 7),
        (2, N'Graphic Design', N'Brand Identity Starter Kit', N'I will design a clean logo, colour palette and basic brand assets for your business.', N'Branding', 220, 5),
        (3, N'Writing', N'SEO Website Article', N'I will write an original, reader-friendly article structured around your target keywords.', N'SEO Writing', 160, 4),
        (4, N'UI/UX Design', N'Mobile App UI Prototype', N'I will create a user-flow and high-fidelity mobile app prototype in Figma.', N'App Interface', 420, 7),
        (5, N'Digital Marketing', N'Social Media Content Plan', N'I will prepare a practical social media content calendar and sample creative directions.', N'Social Media', 280, 6),
        (6, N'Mobile App Development', N'Cross-platform App Starter', N'I will build a simple cross-platform app starter with core screens and navigation.', N'Mobile App', 850, 14),
        (7, N'Video & Animation', N'Promotional Video Editing', N'I will edit your clips into a concise promotional video with titles and music balancing.', N'Video Editing', 250, 5),
        (8, N'Photography', N'Product Photo Retouching', N'I will retouch product photographs with consistent lighting and clean backgrounds.', N'Product Photography', 180, 4),
        (9, N'Data Analysis', N'Excel Data Dashboard', N'I will clean your spreadsheet and create a simple dashboard with useful charts.', N'Reporting', 320, 6),
        (10, N'Translation', N'English Malay Translation', N'I will translate your document between English and Malay with a natural tone.', N'Translation', 140, 3),
        (11, N'Web Development', N'WordPress Business Website', N'I will configure a WordPress business site with essential pages and responsive styling.', N'WordPress', 390, 7),
        (12, N'Virtual Assistance', N'Admin Support Package', N'I will help organise online research, data entry and weekly administrative tasks.', N'Admin Support', 120, 5),
        (13, N'Cybersecurity', N'Website Security Review', N'I will review common website security settings and provide a practical findings report.', N'Security Review', 480, 8),
        (14, N'音频制作', N'Podcast Audio Cleanup', N'I will remove common background noise and balance speech for a polished podcast episode.', N'Podcast Editing', 130, 3),
        (15, N'E-commerce', N'Online Shop Product Listing', N'I will organise product descriptions, categories and images for your online shop.', N'E-commerce', 300, 6),
        (16, N'Software Testing', N'Website QA Test Report', N'I will test key website journeys and provide reproducible bug reports.', N'Quality Assurance', 170, 4),
        (17, N'Database Development', N'SQL Database Design', N'I will design relational tables and prepare SQL queries for your small business system.', N'Database', 520, 9),
        (18, N'Graphic Design', N'Social Media Design Pack', N'I will design consistent promotional templates for your social media channels.', N'Social Design', 210, 5),
        (19, N'IT Support', N'Remote IT Troubleshooting', N'I will help diagnose common computer or software problems and document the solution.', N'IT Support', 100, 2),
        (20, N'Cloud Computing', N'Web App Cloud Deployment', N'I will prepare a deployment plan and configure a small web app hosting environment.', N'Cloud Deployment', 650, 10);
    INSERT INTO dbo.Services (FreelancerId, CategoryId, ServiceTitle, Description, Subcategory, Price, DeliveryDays, ServiceStatus)
    SELECT fid.UserId, cid.CategoryId, d.ServiceTitle, d.Description, d.Subcategory, d.Price, d.DeliveryDays, 1
    FROM @ServiceData d
    JOIN @FreelancerIds fid ON fid.FreelancerNo = d.FreelancerNo
    JOIN @CategoryIds cid ON cid.CategoryName = d.CategoryName
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Services s WHERE s.FreelancerId = fid.UserId AND s.ServiceTitle = d.ServiceTitle);

    DECLARE @ServiceIds TABLE (FreelancerNo int PRIMARY KEY, ServiceId int NOT NULL, ServiceTitle nvarchar(200), Price decimal(18,2), DeliveryDays int, FreelancerId int, CategoryId int);
    INSERT INTO @ServiceIds
    SELECT d.FreelancerNo, s.ServiceId, s.ServiceTitle, s.Price, s.DeliveryDays, s.FreelancerId, s.CategoryId
    FROM @ServiceData d JOIN @FreelancerIds fid ON fid.FreelancerNo = d.FreelancerNo
    JOIN dbo.Services s ON s.FreelancerId = fid.UserId AND s.ServiceTitle = d.ServiceTitle;

    INSERT INTO dbo.ServicePackages (ServiceId, Tier, Title, Price, DeliveryDays, Features)
    SELECT si.ServiceId, package.Tier, package.Title, package.Price, package.DeliveryDays, package.Features
    FROM @ServiceIds si
    CROSS APPLY (VALUES
        (1, N'Basic', si.Price, si.DeliveryDays, N'Core deliverable and project communication.'),
        (2, N'Standard', CONVERT(decimal(18,2), si.Price * 1.6), si.DeliveryDays + 2, N'Expanded deliverables, source files and two revisions.'),
        (3, N'Premium', CONVERT(decimal(18,2), si.Price * 2.4), si.DeliveryDays + 4, N'Full package, priority support and additional revisions.')
    ) AS package(Tier, Title, Price, DeliveryDays, Features)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ServicePackages p WHERE p.ServiceId = si.ServiceId AND p.Tier = package.Tier);

    /* Each freelancer gets one portfolio showcase entry. No fake private-file rows are created. */
    INSERT INTO dbo.Portfolios (FreelancerId, ProjectTitle, Description, ImageUrl, ProjectUrl, AttachmentFileId, CreatedDate)
    SELECT ids.UserId, d.ServiceTitle + N' - Showcase Project',
           N'Demo portfolio case study demonstrating ' + LOWER(d.ServiceTitle) + N' work, project planning and delivery.',
           NULL, CONCAT(N'https://example.com/portfolio/demo-', RIGHT(CONCAT(N'00', d.FreelancerNo), 2)), NULL, DATEADD(day, -d.FreelancerNo, @Now)
    FROM @ServiceData d JOIN @FreelancerIds ids ON ids.FreelancerNo = d.FreelancerNo
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Portfolios p WHERE p.FreelancerId = ids.UserId AND p.ProjectTitle = d.ServiceTitle + N' - Showcase Project');

    DECLARE @FreelancerSkillData TABLE (FreelancerNo int, SkillName nvarchar(120), PRIMARY KEY(FreelancerNo, SkillName));
    INSERT INTO @FreelancerSkillData VALUES
        (1, N'HTML'),
        (1, N'CSS'),
        (1, N'JavaScript'),
        (2, N'Photoshop'),
        (2, N'Illustrator'),
        (2, N'Figma'),
        (3, N'Copywriting'),
        (3, N'SEO'),
        (3, N'Social Media'),
        (4, N'Figma'),
        (4, N'UI Design'),
        (4, N'Photoshop'),
        (5, N'Social Media'),
        (5, N'Copywriting'),
        (5, N'SEO'),
        (6, N'JavaScript'),
        (6, N'React'),
        (6, N'UI Design'),
        (7, N'Video Editing'),
        (7, N'Photoshop'),
        (7, N'Social Media'),
        (8, N'Photoshop'),
        (8, N'Illustrator'),
        (8, N'Social Media'),
        (9, N'Data Analysis'),
        (9, N'SQL'),
        (9, N'Python'),
        (10, N'Copywriting'),
        (10, N'Testing'),
        (10, N'Social Media'),
        (11, N'WordPress'),
        (11, N'HTML'),
        (11, N'CSS'),
        (12, N'Data Analysis'),
        (12, N'Testing'),
        (12, N'Copywriting'),
        (13, N'SQL'),
        (13, N'Testing'),
        (13, N'ASP.NET Core'),
        (14, N'Video Editing'),
        (14, N'Photoshop'),
        (14, N'Social Media'),
        (15, N'E-commerce'),
        (15, N'Copywriting'),
        (15, N'SEO'),
        (16, N'Testing'),
        (16, N'JavaScript'),
        (16, N'SQL'),
        (17, N'SQL'),
        (17, N'C#'),
        (17, N'ASP.NET Core'),
        (18, N'Photoshop'),
        (18, N'Illustrator'),
        (18, N'Social Media'),
        (19, N'IT Support'),
        (19, N'Testing'),
        (19, N'SQL'),
        (20, N'ASP.NET Core'),
        (20, N'SQL'),
        (20, N'Python');
    INSERT INTO dbo.FreelancerSkills (FreelancerId, SkillId)
    SELECT fid.UserId, sid.SkillId FROM @FreelancerSkillData d
    JOIN @FreelancerIds fid ON fid.FreelancerNo = d.FreelancerNo
    JOIN @SkillIds sid ON sid.SkillName = d.SkillName
    WHERE NOT EXISTS (SELECT 1 FROM dbo.FreelancerSkills fs WHERE fs.FreelancerId = fid.UserId AND fs.SkillId = sid.SkillId);

    DECLARE @ServiceTagData TABLE (FreelancerNo int, TagName nvarchar(80), PRIMARY KEY(FreelancerNo, TagName));
    INSERT INTO @ServiceTagData VALUES
        (1, N'website'),
        (1, N'responsive'),
        (2, N'branding'),
        (2, N'creative'),
        (3, N'content'),
        (3, N'SEO'),
        (4, N'design'),
        (4, N'mobile'),
        (5, N'marketing'),
        (5, N'social'),
        (6, N'mobile'),
        (6, N'development'),
        (7, N'video'),
        (7, N'creative'),
        (8, N'creative'),
        (8, N'professional'),
        (9, N'business'),
        (9, N'database'),
        (10, N'content'),
        (10, N'professional'),
        (11, N'website'),
        (11, N'business'),
        (12, N'support'),
        (12, N'business'),
        (13, N'support'),
        (13, N'professional'),
        (14, N'video'),
        (14, N'content'),
        (15, N'ecommerce'),
        (15, N'business'),
        (16, N'support'),
        (16, N'custom'),
        (17, N'database'),
        (17, N'development'),
        (18, N'social'),
        (18, N'design'),
        (19, N'support'),
        (19, N'fast-delivery'),
        (20, N'development'),
        (20, N'custom');
    INSERT INTO dbo.ServiceTags (ServiceId, TagId)
    SELECT si.ServiceId, ti.TagId FROM @ServiceTagData d
    JOIN @ServiceIds si ON si.FreelancerNo = d.FreelancerNo
    JOIN @TagIds ti ON ti.TagName = d.TagName
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ServiceTags st WHERE st.ServiceId = si.ServiceId AND st.TagId = ti.TagId);

    DECLARE @JobData TABLE (
        JobNo int PRIMARY KEY, CustomerNo int, Title nvarchar(200), Description nvarchar(4000), CategoryName nvarchar(120),
        RequiredSkills nvarchar(1000), MinimumBudget decimal(18,2), Budget decimal(18,2), ExpectedDays int, ExperienceLevel int
    );
    INSERT INTO @JobData VALUES
        (1, 1, N'Create a website for a local cafe', N'We need a welcoming website showing our menu, opening hours, location and contact details.', N'Web Development', N'HTML, CSS, JavaScript', 500, 800, 18, 2),
        (2, 2, N'Design a new fitness studio logo', N'We are refreshing our studio brand and need a logo with a simple colour guide.', N'Graphic Design', N'Logo design, Illustrator', 250, 450, 10, 2),
        (3, 3, N'Write five educational blog articles', N'Prepare five useful articles for parents comparing learning programmes.', N'Writing', N'Research, Copywriting, SEO', 450, 700, 14, 2),
        (4, 4, N'Design a tuition app prototype', N'Create a student-friendly app prototype for class schedules and lesson booking.', N'UI/UX Design', N'Figma, UI Design', 800, 1200, 21, 3),
        (5, 5, N'Plan one month of social media posts', N'We need a monthly content plan with captions and campaign themes.', N'Digital Marketing', N'Social Media, Copywriting', 350, 600, 14, 2),
        (6, 6, N'Develop a simple booking mobile app', N'Create an initial mobile app flow for service browsing and booking requests.', N'Mobile App Development', N'JavaScript, UI Design', 1200, 1800, 30, 3),
        (7, 7, N'Edit three short travel videos', N'Edit three vertical clips for our travel social media accounts.', N'Video & Animation', N'Video Editing', 300, 500, 12, 2),
        (8, 8, N'Retouch twenty product photos', N'Clean up product photos for our stationery online catalogue.', N'Photography', N'Photoshop, Photography', 220, 380, 8, 2),
        (9, 9, N'Build a monthly sales dashboard', N'Prepare a dashboard from our sales spreadsheet with monthly comparisons.', N'Data Analysis', N'Excel, Data Analysis', 450, 750, 15, 2),
        (10, 10, N'Translate a clinic information leaflet', N'Translate our clinic leaflet from English to Malay and retain a friendly tone.', N'Translation', N'Translation, Malay, English', 180, 300, 7, 2),
        (11, 11, N'Refresh our WordPress website', N'Update page layouts and improve the mobile experience of our existing website.', N'Web Development', N'WordPress, CSS', 600, 900, 16, 2),
        (12, 12, N'Organise customer enquiry records', N'Help us organise enquiry records and prepare a weekly summary spreadsheet.', N'Virtual Assistance', N'Data Entry, Excel', 200, 350, 10, 1),
        (13, 13, N'Review website security settings', N'Prepare a basic review of security configuration and suggested improvements.', N'Cybersecurity', N'Security Review, Web', 700, 1000, 20, 3),
        (14, 14, N'Clean up four podcast episodes', N'Remove distracting noise and balance the audio for four podcast episodes.', N'音频制作', N'Audio Editing, Podcast', 260, 420, 10, 2),
        (15, 15, N'Prepare our online shop catalogue', N'Organise twenty product listings with consistent product descriptions.', N'E-commerce', N'E-commerce, Copywriting', 400, 650, 14, 2),
        (16, 16, N'Test a new registration workflow', N'Test account registration, email validation and the main user journeys.', N'Software Testing', N'Testing, QA', 300, 480, 12, 2),
        (17, 17, N'Design a customer database', N'Create a relational database structure for customers, orders and products.', N'Database Development', N'SQL, Database Design', 900, 1300, 21, 3),
        (18, 18, N'Create campaign social graphics', N'Design ten social media visuals for a seasonal promotion.', N'Graphic Design', N'Photoshop, Social Media', 350, 550, 12, 2),
        (19, 19, N'Troubleshoot staff computer issues', N'Prepare a support session for common desktop and printer issues.', N'IT Support', N'IT Support, Troubleshooting', 150, 280, 7, 2),
        (20, 20, N'Deploy a small business web portal', N'Prepare hosting and deployment for our internal web portal.', N'Cloud Computing', N'Cloud, ASP.NET Core', 1100, 1600, 24, 3);
    INSERT INTO dbo.JobRequests
        (CustomerId, Title, Description, Budget, MinimumBudget, CategoryId, RequiredSkills, ExpectedDays, PreferredExperienceLevel,
         RequiredLanguages, RequiredTimeZoneId, RequireAllSkills, StrictBudget, StrictDeadline, StartDateUtc, DeadlineUtc,
         CreatedAtUtc, Status, IsArchived, HiredFreelancerId, HiredAtUtc, FinalSubmittedAtUtc, ProjectApprovedAtUtc, PaymentPlan)
    SELECT cids.UserId, d.Title, d.Description, d.Budget, d.MinimumBudget, cats.CategoryId, d.RequiredSkills, d.ExpectedDays,
           d.ExperienceLevel, N'English, Malay', N'Asia/Kuala_Lumpur', 0, 0, 0,
           DATEADD(day, 2 + (d.JobNo % 5), @Today), DATEADD(day, 2 + (d.JobNo % 5) + d.ExpectedDays, @Today),
           DATEADD(day, -d.JobNo, @Now), 1, 0, NULL, NULL, NULL, NULL, NULL
    FROM @JobData d JOIN @CustomerIds cids ON cids.CustomerNo = d.CustomerNo
    JOIN @CategoryIds cats ON cats.CategoryName = d.CategoryName
    WHERE NOT EXISTS (SELECT 1 FROM dbo.JobRequests j WHERE j.CustomerId = cids.UserId AND j.Title = d.Title);

    DECLARE @JobIds TABLE (JobNo int PRIMARY KEY, JobRequestId int NOT NULL, CustomerId int NOT NULL);
    INSERT INTO @JobIds
    SELECT d.JobNo, j.JobRequestId, j.CustomerId FROM @JobData d
    JOIN @CustomerIds cids ON cids.CustomerNo = d.CustomerNo
    JOIN dbo.JobRequests j ON j.CustomerId = cids.UserId AND j.Title = d.Title;

    /* Normal applications: one pending proposal for each normal job. */
    INSERT INTO dbo.JobProposals (JobRequestId, FreelancerId, CoverLetter, BidAmount, EstimatedDays, SubmittedAtUtc, Status, ResumeFileId)
    SELECT jobs.JobRequestId, fids.UserId,
           N'Hello, I have reviewed your requirements for ' + d.Title + N'. I can complete the work with clear communication, progress updates and a quality review before delivery.',
           CONVERT(decimal(18,2), d.Budget * 0.9), CASE WHEN d.ExpectedDays > 2 THEN d.ExpectedDays - 2 ELSE d.ExpectedDays END,
           DATEADD(hour, -d.JobNo, @Now), 1, NULL
    FROM @JobData d JOIN @JobIds jobs ON jobs.JobNo = d.JobNo
    JOIN @FreelancerIds fids ON fids.FreelancerNo = ((d.JobNo + 3) % 20) + 1
    WHERE NOT EXISTS (SELECT 1 FROM dbo.JobProposals p WHERE p.JobRequestId = jobs.JobRequestId AND p.FreelancerId = fids.UserId);

    /* Normal job conversations and notifications. */
    INSERT INTO dbo.Messages (SenderId, ReceiverId, MessageContent, SentDate, IsRead)
    SELECT jobs.CustomerId, proposals.FreelancerId,
           N'Hello, I would like to discuss the requirements for ' + d.Title + N'. Please let me know if you need more information.',
           DATEADD(hour, -d.JobNo, @Now), 0
    FROM @JobData d JOIN @JobIds jobs ON jobs.JobNo = d.JobNo
    JOIN dbo.JobProposals proposals ON proposals.JobRequestId = jobs.JobRequestId
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Messages m WHERE m.SenderId = jobs.CustomerId AND m.ReceiverId = proposals.FreelancerId AND m.MessageContent LIKE N'%'+d.Title+N'%');

    INSERT INTO dbo.Notifications (UserId, NotificationType, Title, Content, RelatedProjectId, RelatedOrderId, EventKey, CreatedDate, IsRead)
    SELECT proposals.FreelancerId, 4, N'New demo job opportunity', N'A sample client has posted ' + d.Title + N'.', jobs.JobRequestId, NULL,
           CONCAT(N'fms-import-job-', RIGHT(CONCAT(N'00', d.JobNo), 2)), DATEADD(hour, -d.JobNo, @Now), 0
    FROM @JobData d JOIN @JobIds jobs ON jobs.JobNo = d.JobNo
    JOIN dbo.JobProposals proposals ON proposals.JobRequestId = jobs.JobRequestId
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications n WHERE n.EventKey = CONCAT(N'fms-import-job-', RIGHT(CONCAT(N'00', d.JobNo), 2)));

    /* Five separate specific-service requests. They are pending invitations, not public jobs or normal applications. */
    DECLARE @DirectOrderData TABLE (OrderNo int PRIMARY KEY, CustomerNo int, FreelancerNo int, RequestTitle nvarchar(200), ServiceTitle nvarchar(200));
    INSERT INTO @DirectOrderData VALUES
        (1, 16, 1, N'Specific service request - Responsive Business Website', N'Responsive Business Website'),
        (2, 17, 2, N'Specific service request - Brand Identity Starter Kit', N'Brand Identity Starter Kit'),
        (3, 18, 3, N'Specific service request - SEO Website Article', N'SEO Website Article'),
        (4, 19, 4, N'Specific service request - Mobile App UI Prototype', N'Mobile App UI Prototype'),
        (5, 20, 5, N'Specific service request - Social Media Content Plan', N'Social Media Content Plan');
    INSERT INTO dbo.JobRequests
        (CustomerId, Title, Description, Budget, MinimumBudget, CategoryId, RequiredSkills, ExpectedDays, PreferredExperienceLevel,
         RequiredLanguages, RequiredTimeZoneId, RequireAllSkills, StrictBudget, StrictDeadline, StartDateUtc, DeadlineUtc,
         CreatedAtUtc, Status, IsArchived, HiredFreelancerId, HiredAtUtc, FinalSubmittedAtUtc, ProjectApprovedAtUtc, PaymentPlan)
    SELECT cids.UserId, d.RequestTitle,
           N'I would like to order the selected service: ' + s.ServiceTitle + N'. Please review this brief and let me know whether you can accept the request.',
           CONVERT(decimal(18,2), pkg.Price), NULL, s.CategoryId, NULL, pkg.DeliveryDays, NULL, N'English, Malay', N'Asia/Kuala_Lumpur',
           0, 0, 0, DATEADD(day, 2, @Today), DATEADD(day, 2 + pkg.DeliveryDays, @Today), DATEADD(hour, -d.OrderNo, @Now),
           1, 0, NULL, NULL, NULL, NULL, NULL
    FROM @DirectOrderData d
    JOIN @CustomerIds cids ON cids.CustomerNo = d.CustomerNo
    JOIN @ServiceIds sids ON sids.FreelancerNo = d.FreelancerNo
    JOIN dbo.Services s ON s.ServiceId = sids.ServiceId AND s.ServiceTitle = d.ServiceTitle
    JOIN dbo.ServicePackages pkg ON pkg.ServiceId = s.ServiceId AND pkg.Tier = 2
    WHERE NOT EXISTS (SELECT 1 FROM dbo.JobRequests j WHERE j.CustomerId = cids.UserId AND j.Title = d.RequestTitle);

    DECLARE @DirectJobMap TABLE (OrderNo int PRIMARY KEY, JobRequestId int NOT NULL, CustomerId int NOT NULL);
    INSERT INTO @DirectJobMap
    SELECT d.OrderNo, j.JobRequestId, j.CustomerId FROM @DirectOrderData d
    JOIN @CustomerIds cids ON cids.CustomerNo = d.CustomerNo
    JOIN dbo.JobRequests j ON j.CustomerId = cids.UserId AND j.Title = d.RequestTitle;

    INSERT INTO dbo.ServiceOrderInvitations (JobRequestId, ServiceId, ServicePackageId, FreelancerId, ServiceTitle, PackageTitle, AgreedPrice, DeliveryDays, Status, DeclineReason, CreatedAtUtc, RespondedAtUtc)
    SELECT jobs.JobRequestId, s.ServiceId, pkg.ServicePackageId, s.FreelancerId, s.ServiceTitle, pkg.Title, pkg.Price, pkg.DeliveryDays, 1, NULL, DATEADD(hour, -d.OrderNo, @Now), NULL
    FROM @DirectOrderData d JOIN @DirectJobMap jobs ON jobs.OrderNo = d.OrderNo
    JOIN @ServiceIds sid ON sid.FreelancerNo = d.FreelancerNo
    JOIN dbo.Services s ON s.ServiceId = sid.ServiceId AND s.ServiceTitle = d.ServiceTitle
    JOIN dbo.ServicePackages pkg ON pkg.ServiceId = s.ServiceId AND pkg.Tier = 2
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ServiceOrderInvitations inv WHERE inv.JobRequestId = jobs.JobRequestId);

    INSERT INTO dbo.Notifications (UserId, NotificationType, Title, Content, RelatedProjectId, RelatedOrderId, EventKey, CreatedDate, IsRead)
    SELECT s.FreelancerId, 4, N'New service order — your response is needed',
           N'A client ordered your service ' + s.ServiceTitle + N' with the Standard package. Review the request and accept or decline.',
           jobs.JobRequestId, NULL, CONCAT(N'fms-import-service-order-', RIGHT(CONCAT(N'00', d.OrderNo), 2)), DATEADD(hour, -d.OrderNo, @Now), 0
    FROM @DirectOrderData d JOIN @DirectJobMap jobs ON jobs.OrderNo = d.OrderNo
    JOIN @ServiceIds sid ON sid.FreelancerNo = d.FreelancerNo
    JOIN dbo.Services s ON s.ServiceId = sid.ServiceId
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Notifications n WHERE n.EventKey = CONCAT(N'fms-import-service-order-', RIGHT(CONCAT(N'00', d.OrderNo), 2)));

    COMMIT TRANSACTION;
    PRINT 'FMS demo data import completed. Existing records were preserved; only missing demo rows were added.';
    PRINT 'New demo-user password: Demo@12345. Existing demo users keep their current password hash.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
