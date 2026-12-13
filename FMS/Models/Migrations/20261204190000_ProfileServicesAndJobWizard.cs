using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FMS.Models.Migrations;

[DbContext(typeof(DB))]
[Migration("20261204190000_ProfileServicesAndJobWizard")]
public sealed partial class ProfileServicesAndJobWizard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "Headline", table: "FreelancerProfiles", type: "nvarchar(160)", maxLength: 160, nullable: true);
        migrationBuilder.AddColumn<string>(name: "Location", table: "FreelancerProfiles", type: "nvarchar(160)", maxLength: 160, nullable: true);
        migrationBuilder.AddColumn<string>(name: "Education", table: "FreelancerProfiles", type: "nvarchar(3000)", maxLength: 3000, nullable: true);
        migrationBuilder.AddColumn<string>(name: "Certifications", table: "FreelancerProfiles", type: "nvarchar(3000)", maxLength: 3000, nullable: true);
        migrationBuilder.AddColumn<string>(name: "CoverImage", table: "FreelancerProfiles", type: "nvarchar(500)", maxLength: 500, nullable: true);

        migrationBuilder.AddColumn<DateTime>(name: "StartDateUtc", table: "JobRequests", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<bool>(name: "IsArchived", table: "JobRequests", type: "bit", nullable: false, defaultValue: false);

        migrationBuilder.AddColumn<string>(name: "Subcategory", table: "Services", type: "nvarchar(120)", maxLength: 120, nullable: true);
        migrationBuilder.DropColumn(name: "RevisionLimit", table: "Services");
        migrationBuilder.AddColumn<string>(name: "MediaType", table: "ServiceImages", type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "image");

        migrationBuilder.CreateTable(
            name: "ServicePackages",
            columns: table => new
            {
                ServicePackageId = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                ServiceId = table.Column<int>(type: "int", nullable: false),
                Tier = table.Column<int>(type: "int", nullable: false),
                Title = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                DeliveryDays = table.Column<int>(type: "int", nullable: false),
                Features = table.Column<string>(type: "nvarchar(3000)", maxLength: 3000, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ServicePackages", x => x.ServicePackageId);
                table.ForeignKey("FK_ServicePackages_Services_ServiceId", x => x.ServiceId, "Services", "ServiceId", onDelete: ReferentialAction.Cascade);
                table.CheckConstraint("CK_ServicePackages_Price", "[Price] > 0");
                table.CheckConstraint("CK_ServicePackages_DeliveryDays", "[DeliveryDays] BETWEEN 1 AND 3650");
                table.CheckConstraint("CK_ServicePackages_Tier", "[Tier] IN (1, 2, 3)");
            });

        migrationBuilder.CreateTable(
            name: "JobRequestAttachments",
            columns: table => new
            {
                JobRequestAttachmentId = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                JobRequestId = table.Column<int>(type: "int", nullable: false),
                PrivateFileId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JobRequestAttachments", x => x.JobRequestAttachmentId);
                table.ForeignKey("FK_JobRequestAttachments_JobRequests_JobRequestId", x => x.JobRequestId, "JobRequests", "JobRequestId", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_JobRequestAttachments_PrivateFiles_PrivateFileId", x => x.PrivateFileId, "PrivateFiles", "PrivateFileId", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(name: "IX_ServicePackages_ServiceId_Tier", table: "ServicePackages", columns: new[] { "ServiceId", "Tier" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_JobRequestAttachments_JobRequestId", table: "JobRequestAttachments", column: "JobRequestId");
        migrationBuilder.CreateIndex(name: "IX_JobRequestAttachments_PrivateFileId", table: "JobRequestAttachments", column: "PrivateFileId", unique: true);

        // Existing single-price services receive a Basic, Standard and Premium record.
        migrationBuilder.Sql(@"
INSERT INTO [ServicePackages] ([ServiceId],[Tier],[Title],[Price],[DeliveryDays],[Features])
SELECT [ServiceId], 1, N'Basic', CASE WHEN [Price] > 0 THEN [Price] ELSE 1 END,
       CASE WHEN [DeliveryDays] BETWEEN 1 AND 3650 THEN [DeliveryDays] ELSE 7 END, N'Core service deliverable'
FROM [Services];
INSERT INTO [ServicePackages] ([ServiceId],[Tier],[Title],[Price],[DeliveryDays],[Features])
SELECT [ServiceId], 2, N'Standard', CASE WHEN [Price] > 0 THEN ROUND([Price] * 1.7, 2) ELSE 1.70 END,
       CASE WHEN [DeliveryDays] BETWEEN 1 AND 3648 THEN [DeliveryDays] + 2 ELSE 9 END, N'Core service deliverable' + CHAR(10) + N'Additional detail'
FROM [Services];
INSERT INTO [ServicePackages] ([ServiceId],[Tier],[Title],[Price],[DeliveryDays],[Features])
SELECT [ServiceId], 3, N'Premium', CASE WHEN [Price] > 0 THEN ROUND([Price] * 2.5, 2) ELSE 2.50 END,
       CASE WHEN [DeliveryDays] BETWEEN 1 AND 3646 THEN [DeliveryDays] + 4 ELSE 11 END, N'Core service deliverable' + CHAR(10) + N'Expanded deliverables' + CHAR(10) + N'Priority delivery'
FROM [Services];
");

        migrationBuilder.DropCheckConstraint(name: "CK_ProjectContracts_Status", table: "ProjectContracts");
        migrationBuilder.AddCheckConstraint(name: "CK_ProjectContracts_Status", table: "ProjectContracts", sql: "[ContractStatus] BETWEEN 1 AND 8");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(name: "CK_ProjectContracts_Status", table: "ProjectContracts");
        migrationBuilder.AddCheckConstraint(name: "CK_ProjectContracts_Status", table: "ProjectContracts", sql: "[ContractStatus] BETWEEN 1 AND 7");
        migrationBuilder.DropTable(name: "JobRequestAttachments");
        migrationBuilder.DropTable(name: "ServicePackages");
        migrationBuilder.DropColumn(name: "MediaType", table: "ServiceImages");
        migrationBuilder.DropColumn(name: "Subcategory", table: "Services");
        migrationBuilder.AddColumn<int>(name: "RevisionLimit", table: "Services", type: "int", nullable: false, defaultValue: 0);
        migrationBuilder.DropColumn(name: "StartDateUtc", table: "JobRequests");
        migrationBuilder.DropColumn(name: "IsArchived", table: "JobRequests");
        migrationBuilder.DropColumn(name: "Headline", table: "FreelancerProfiles");
        migrationBuilder.DropColumn(name: "Location", table: "FreelancerProfiles");
        migrationBuilder.DropColumn(name: "Education", table: "FreelancerProfiles");
        migrationBuilder.DropColumn(name: "Certifications", table: "FreelancerProfiles");
        migrationBuilder.DropColumn(name: "CoverImage", table: "FreelancerProfiles");
    }
}
