using FMS.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FMS.Models.Migrations;

[DbContext(typeof(DB))]
[Migration("20261205210000_DirectServiceInvitationsAndProposalFiles")]
public sealed partial class DirectServiceInvitationsAndProposalFiles : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ServiceOrderInvitations",
            columns: table => new
            {
                ServiceOrderInvitationId = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                JobRequestId = table.Column<int>(type: "int", nullable: false),
                ServiceId = table.Column<int>(type: "int", nullable: false),
                ServicePackageId = table.Column<int>(type: "int", nullable: true),
                FreelancerId = table.Column<int>(type: "int", nullable: false),
                ServiceTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                PackageTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                AgreedPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                DeliveryDays = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                DeclineReason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                RespondedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ServiceOrderInvitations", x => x.ServiceOrderInvitationId);
                table.ForeignKey("FK_ServiceOrderInvitations_JobRequests_JobRequestId", x => x.JobRequestId,
                    "JobRequests", "JobRequestId", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_ServiceOrderInvitations_FreelancerProfiles_FreelancerId", x => x.FreelancerId,
                    "FreelancerProfiles", "FreelancerId", onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_ServiceOrderInvitations_AgreedPrice", "[AgreedPrice] > 0");
                table.CheckConstraint("CK_ServiceOrderInvitations_DeliveryDays", "[DeliveryDays] BETWEEN 1 AND 3650");
                table.CheckConstraint("CK_ServiceOrderInvitations_Status", "[Status] IN (1, 2, 3)");
            });

        migrationBuilder.CreateTable(
            name: "JobProposalAttachments",
            columns: table => new
            {
                JobProposalAttachmentId = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                JobProposalId = table.Column<int>(type: "int", nullable: false),
                PrivateFileId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JobProposalAttachments", x => x.JobProposalAttachmentId);
                table.ForeignKey("FK_JobProposalAttachments_JobProposals_JobProposalId", x => x.JobProposalId,
                    "JobProposals", "JobProposalId", onDelete: ReferentialAction.Cascade);
                table.ForeignKey("FK_JobProposalAttachments_PrivateFiles_PrivateFileId", x => x.PrivateFileId,
                    "PrivateFiles", "PrivateFileId", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(name: "IX_ServiceOrderInvitations_JobRequestId", table: "ServiceOrderInvitations",
            column: "JobRequestId", unique: true);
        migrationBuilder.CreateIndex(name: "IX_ServiceOrderInvitations_FreelancerId", table: "ServiceOrderInvitations",
            column: "FreelancerId");
        migrationBuilder.CreateIndex(name: "IX_JobProposalAttachments_JobProposalId", table: "JobProposalAttachments",
            column: "JobProposalId");
        migrationBuilder.CreateIndex(name: "IX_JobProposalAttachments_PrivateFileId", table: "JobProposalAttachments",
            column: "PrivateFileId", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "JobProposalAttachments");
        migrationBuilder.DropTable(name: "ServiceOrderInvitations");
    }
}
