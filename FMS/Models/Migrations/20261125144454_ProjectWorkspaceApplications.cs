using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    [DbContext(typeof(DB))]
    [Migration("20261125144454_ProjectWorkspaceApplications")]
    public partial class ProjectWorkspaceApplications : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PrivateFiles",
                columns: table => new
                {
                    PrivateFileId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OwnerUserId = table.Column<int>(type: "int", nullable: false),
                    StorageName = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OriginalFileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Length = table.Column<long>(type: "bigint", nullable: false),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivateFiles", x => x.PrivateFileId);
                    table.ForeignKey(
                        name: "FK_PrivateFiles_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddColumn<int>(
                name: "AttachmentFileId",
                table: "Portfolios",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResumeFileId",
                table: "FreelancerProfiles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResumeFileId",
                table: "JobProposals",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "JobProposals",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE proposal
                SET Status = CASE
                    WHEN job.HiredFreelancerId = proposal.FreelancerId THEN 2
                    WHEN job.HiredFreelancerId IS NOT NULL THEN 3
                    ELSE 1
                END
                FROM JobProposals AS proposal
                INNER JOIN JobRequests AS job ON job.JobRequestId = proposal.JobRequestId;
                """);

            migrationBuilder.CreateTable(
                name: "ProjectUpdates",
                columns: table => new
                {
                    ProjectUpdateId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobRequestId = table.Column<int>(type: "int", nullable: false),
                    AuthorUserId = table.Column<int>(type: "int", nullable: false),
                    ProjectMilestoneId = table.Column<int>(type: "int", nullable: true),
                    Content = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ExternalUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectUpdates", x => x.ProjectUpdateId);
                    table.ForeignKey(
                        name: "FK_ProjectUpdates_JobRequests_JobRequestId",
                        column: x => x.JobRequestId,
                        principalTable: "JobRequests",
                        principalColumn: "JobRequestId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectUpdates_ProjectMilestones_ProjectMilestoneId",
                        column: x => x.ProjectMilestoneId,
                        principalTable: "ProjectMilestones",
                        principalColumn: "ProjectMilestoneId",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_ProjectUpdates_Users_AuthorUserId",
                        column: x => x.AuthorUserId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectSubmissions",
                columns: table => new
                {
                    ProjectSubmissionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobRequestId = table.Column<int>(type: "int", nullable: false),
                    ProjectMilestoneId = table.Column<int>(type: "int", nullable: true),
                    FreelancerId = table.Column<int>(type: "int", nullable: false),
                    PrivateFileId = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    UploadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectSubmissions", x => x.ProjectSubmissionId);
                    table.ForeignKey(
                        name: "FK_ProjectSubmissions_FreelancerProfiles_FreelancerId",
                        column: x => x.FreelancerId,
                        principalTable: "FreelancerProfiles",
                        principalColumn: "FreelancerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectSubmissions_JobRequests_JobRequestId",
                        column: x => x.JobRequestId,
                        principalTable: "JobRequests",
                        principalColumn: "JobRequestId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectSubmissions_PrivateFiles_PrivateFileId",
                        column: x => x.PrivateFileId,
                        principalTable: "PrivateFiles",
                        principalColumn: "PrivateFileId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectSubmissions_ProjectMilestones_ProjectMilestoneId",
                        column: x => x.ProjectMilestoneId,
                        principalTable: "ProjectMilestones",
                        principalColumn: "ProjectMilestoneId",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId_OrderId",
                table: "Reviews");

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Orders_OrderId",
                table: "Reviews");

            migrationBuilder.DropIndex(name: "IX_Reviews_OrderId", table: "Reviews");
            migrationBuilder.DropIndex(name: "IX_Reviews_OrderItemId", table: "Reviews");
            migrationBuilder.DropIndex(name: "IX_Reviews_OrderItemId_OrderId", table: "Reviews");

            migrationBuilder.AlterColumn<int>(
                name: "OrderItemId",
                table: "Reviews",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<int>(
                name: "OrderId",
                table: "Reviews",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<int>(
                name: "JobRequestId",
                table: "Reviews",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_JobProposals_Status",
                table: "JobProposals",
                sql: "[Status] IN (1, 2, 3, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reviews_Source",
                table: "Reviews",
                sql: "(([OrderId] IS NOT NULL AND [OrderItemId] IS NOT NULL AND [JobRequestId] IS NULL) OR ([OrderId] IS NULL AND [OrderItemId] IS NULL AND [JobRequestId] IS NOT NULL))");

            migrationBuilder.CreateIndex("IX_PrivateFiles_OwnerUserId", "PrivateFiles", "OwnerUserId");
            migrationBuilder.CreateIndex("IX_PrivateFiles_StorageName", "PrivateFiles", "StorageName", unique: true);
            migrationBuilder.CreateIndex("IX_Portfolios_AttachmentFileId", "Portfolios", "AttachmentFileId");
            migrationBuilder.CreateIndex("IX_FreelancerProfiles_ResumeFileId", "FreelancerProfiles", "ResumeFileId");
            migrationBuilder.CreateIndex("IX_ProjectUpdates_AuthorUserId", "ProjectUpdates", "AuthorUserId");
            migrationBuilder.CreateIndex("IX_ProjectUpdates_JobRequestId_CreatedAtUtc", "ProjectUpdates", new[] { "JobRequestId", "CreatedAtUtc" });
            migrationBuilder.CreateIndex("IX_ProjectUpdates_ProjectMilestoneId", "ProjectUpdates", "ProjectMilestoneId");
            migrationBuilder.CreateIndex("IX_ProjectSubmissions_FreelancerId", "ProjectSubmissions", "FreelancerId");
            migrationBuilder.CreateIndex("IX_ProjectSubmissions_JobRequestId_UploadedAtUtc", "ProjectSubmissions", new[] { "JobRequestId", "UploadedAtUtc" });
            migrationBuilder.CreateIndex("IX_ProjectSubmissions_PrivateFileId", "ProjectSubmissions", "PrivateFileId");
            migrationBuilder.CreateIndex("IX_ProjectSubmissions_ProjectMilestoneId", "ProjectSubmissions", "ProjectMilestoneId");
            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderId",
                table: "Reviews",
                column: "OrderId",
                unique: true,
                filter: "[OrderId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews",
                column: "OrderItemId",
                unique: true,
                filter: "[OrderItemId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId_OrderId",
                table: "Reviews",
                columns: new[] { "OrderItemId", "OrderId" },
                unique: true,
                filter: "[OrderItemId] IS NOT NULL AND [OrderId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
            migrationBuilder.CreateIndex(
                name: "IX_Reviews_JobRequestId",
                table: "Reviews",
                column: "JobRequestId",
                unique: true,
                filter: "[JobRequestId] IS NOT NULL AND [DeletedAtUtc] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Portfolios_PrivateFiles_AttachmentFileId",
                table: "Portfolios",
                column: "AttachmentFileId",
                principalTable: "PrivateFiles",
                principalColumn: "PrivateFileId",
                onDelete: ReferentialAction.SetNull);
            migrationBuilder.AddForeignKey(
                name: "FK_FreelancerProfiles_PrivateFiles_ResumeFileId",
                table: "FreelancerProfiles",
                column: "ResumeFileId",
                principalTable: "PrivateFiles",
                principalColumn: "PrivateFileId",
                onDelete: ReferentialAction.SetNull);
            migrationBuilder.AddForeignKey(
                name: "FK_JobProposals_PrivateFiles_ResumeFileId",
                table: "JobProposals",
                column: "ResumeFileId",
                principalTable: "PrivateFiles",
                principalColumn: "PrivateFileId",
                onDelete: ReferentialAction.SetNull);
            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_JobRequests_JobRequestId",
                table: "Reviews",
                column: "JobRequestId",
                principalTable: "JobRequests",
                principalColumn: "JobRequestId",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId_OrderId",
                table: "Reviews",
                columns: new[] { "OrderItemId", "OrderId" },
                principalTable: "OrderItems",
                principalColumns: new[] { "OrderItemId", "OrderId" },
                onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Orders_OrderId",
                table: "Reviews",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Restrict);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM Reviews WHERE JobRequestId IS NOT NULL)
                    THROW 50002, 'Project reviews exist. Export or remove them before rolling back ProjectWorkspaceApplications.', 1;
                """);

            migrationBuilder.DropForeignKey("FK_Reviews_JobRequests_JobRequestId", "Reviews");
            migrationBuilder.DropForeignKey("FK_Reviews_OrderItems_OrderItemId_OrderId", "Reviews");
            migrationBuilder.DropForeignKey("FK_Reviews_Orders_OrderId", "Reviews");
            migrationBuilder.DropIndex("IX_Reviews_JobRequestId", "Reviews");
            migrationBuilder.DropIndex("IX_Reviews_OrderId", "Reviews");
            migrationBuilder.DropIndex("IX_Reviews_OrderItemId", "Reviews");
            migrationBuilder.DropIndex("IX_Reviews_OrderItemId_OrderId", "Reviews");
            migrationBuilder.DropCheckConstraint("CK_Reviews_Source", "Reviews");

            migrationBuilder.AlterColumn<int>(
                name: "OrderId",
                table: "Reviews",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
            migrationBuilder.AlterColumn<int>(
                name: "OrderItemId",
                table: "Reviews",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
            migrationBuilder.DropColumn(name: "JobRequestId", table: "Reviews");

            migrationBuilder.CreateIndex("IX_Reviews_OrderId", "Reviews", "OrderId", unique: true, filter: "[DeletedAtUtc] IS NULL");
            migrationBuilder.CreateIndex("IX_Reviews_OrderItemId", "Reviews", "OrderItemId", unique: true, filter: "[DeletedAtUtc] IS NULL");
            migrationBuilder.CreateIndex("IX_Reviews_OrderItemId_OrderId", "Reviews", new[] { "OrderItemId", "OrderId" }, unique: true, filter: "[DeletedAtUtc] IS NULL");
            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId_OrderId",
                table: "Reviews",
                columns: new[] { "OrderItemId", "OrderId" },
                principalTable: "OrderItems",
                principalColumns: new[] { "OrderItemId", "OrderId" },
                onDelete: ReferentialAction.Cascade);
            migrationBuilder.AddForeignKey(name: "FK_Reviews_Orders_OrderId", table: "Reviews", column: "OrderId", principalTable: "Orders", principalColumn: "OrderId", onDelete: ReferentialAction.Restrict);
            migrationBuilder.DropCheckConstraint("CK_JobProposals_Status", "JobProposals");
            migrationBuilder.DropColumn(name: "Status", table: "JobProposals");
            migrationBuilder.DropForeignKey("FK_JobProposals_PrivateFiles_ResumeFileId", "JobProposals");
            migrationBuilder.DropForeignKey("FK_FreelancerProfiles_PrivateFiles_ResumeFileId", "FreelancerProfiles");
            migrationBuilder.DropForeignKey("FK_Portfolios_PrivateFiles_AttachmentFileId", "Portfolios");
            migrationBuilder.DropIndex("IX_FreelancerProfiles_ResumeFileId", "FreelancerProfiles");
            migrationBuilder.DropIndex("IX_Portfolios_AttachmentFileId", "Portfolios");
            migrationBuilder.DropColumn(name: "ResumeFileId", table: "JobProposals");
            migrationBuilder.DropColumn(name: "ResumeFileId", table: "FreelancerProfiles");
            migrationBuilder.DropColumn(name: "AttachmentFileId", table: "Portfolios");
            migrationBuilder.DropTable(name: "ProjectSubmissions");
            migrationBuilder.DropTable(name: "ProjectUpdates");
            migrationBuilder.DropTable(name: "PrivateFiles");
        }
    }
}
