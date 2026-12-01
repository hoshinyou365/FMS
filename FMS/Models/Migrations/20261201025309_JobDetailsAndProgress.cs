using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class JobDetailsAndProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ProjectApprovedAtUtc",
                table: "JobRequests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "JobDetails",
                columns: table => new
                {
                    JobDetailsId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobRequestId = table.Column<int>(type: "int", nullable: false),
                    JobTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Requirements = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Deliverables = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    DeadlineUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobDetails", x => x.JobDetailsId);
                    table.ForeignKey(
                        name: "FK_JobDetails_JobRequests_JobRequestId",
                        column: x => x.JobRequestId,
                        principalTable: "JobRequests",
                        principalColumn: "JobRequestId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "JobDetailsReferences",
                columns: table => new
                {
                    JobDetailsReferenceId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobDetailsId = table.Column<int>(type: "int", nullable: false),
                    PrivateFileId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobDetailsReferences", x => x.JobDetailsReferenceId);
                    table.ForeignKey(
                        name: "FK_JobDetailsReferences_JobDetails_JobDetailsId",
                        column: x => x.JobDetailsId,
                        principalTable: "JobDetails",
                        principalColumn: "JobDetailsId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_JobDetailsReferences_PrivateFiles_PrivateFileId",
                        column: x => x.PrivateFileId,
                        principalTable: "PrivateFiles",
                        principalColumn: "PrivateFileId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProgressUpdates",
                columns: table => new
                {
                    ProgressUpdateId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobDetailsId = table.Column<int>(type: "int", nullable: false),
                    FreelancerId = table.Column<int>(type: "int", nullable: false),
                    ProgressPercentage = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    ProofFileId = table.Column<int>(type: "int", nullable: true),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgressUpdates", x => x.ProgressUpdateId);
                    table.CheckConstraint("CK_ProgressUpdates_Percentage", "[ProgressPercentage] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_ProgressUpdates_Status", "[Status] IN (1, 2)");
                    table.CheckConstraint("CK_ProgressUpdates_SubmittedAt", "([Status] = 1 AND [SubmittedAtUtc] IS NULL) OR ([Status] = 2 AND [SubmittedAtUtc] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ProgressUpdates_FreelancerProfiles_FreelancerId",
                        column: x => x.FreelancerId,
                        principalTable: "FreelancerProfiles",
                        principalColumn: "FreelancerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProgressUpdates_JobDetails_JobDetailsId",
                        column: x => x.JobDetailsId,
                        principalTable: "JobDetails",
                        principalColumn: "JobDetailsId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProgressUpdates_PrivateFiles_ProofFileId",
                        column: x => x.ProofFileId,
                        principalTable: "PrivateFiles",
                        principalColumn: "PrivateFileId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobDetails_JobRequestId",
                table: "JobDetails",
                column: "JobRequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobDetailsReferences_JobDetailsId",
                table: "JobDetailsReferences",
                column: "JobDetailsId");

            migrationBuilder.CreateIndex(
                name: "IX_JobDetailsReferences_PrivateFileId",
                table: "JobDetailsReferences",
                column: "PrivateFileId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProgressUpdates_FreelancerId",
                table: "ProgressUpdates",
                column: "FreelancerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProgressUpdates_JobDetailsId_CreatedAtUtc",
                table: "ProgressUpdates",
                columns: new[] { "JobDetailsId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProgressUpdates_ProofFileId",
                table: "ProgressUpdates",
                column: "ProofFileId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF EXISTS (SELECT 1 FROM [JobDetails]) OR EXISTS (SELECT 1 FROM [ProgressUpdates]) " +
                "THROW 51000, 'Job details and progress history cannot be removed by rolling back this migration.', 1;");

            migrationBuilder.DropTable(
                name: "JobDetailsReferences");

            migrationBuilder.DropTable(
                name: "ProgressUpdates");

            migrationBuilder.DropTable(
                name: "JobDetails");

            migrationBuilder.DropColumn(
                name: "ProjectApprovedAtUtc",
                table: "JobRequests");
        }
    }
}
