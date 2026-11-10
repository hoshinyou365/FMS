using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class ContractAndMilestoneTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "HiredAtUtc",
                table: "JobRequests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HiredFreelancerId",
                table: "JobRequests",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProjectMilestones",
                columns: table => new
                {
                    ProjectMilestoneId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobRequestId = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    DueDateUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    ProgressUpdate = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectMilestones", x => x.ProjectMilestoneId);
                    table.CheckConstraint("CK_ProjectMilestones_Status", "[Status] IN (1, 2, 3, 4)");
                    table.ForeignKey(
                        name: "FK_ProjectMilestones_JobRequests_JobRequestId",
                        column: x => x.JobRequestId,
                        principalTable: "JobRequests",
                        principalColumn: "JobRequestId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobRequests_HiredFreelancerId",
                table: "JobRequests",
                column: "HiredFreelancerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMilestones_JobRequestId",
                table: "ProjectMilestones",
                column: "JobRequestId");

            migrationBuilder.AddForeignKey(
                name: "FK_JobRequests_FreelancerProfiles_HiredFreelancerId",
                table: "JobRequests",
                column: "HiredFreelancerId",
                principalTable: "FreelancerProfiles",
                principalColumn: "FreelancerId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobRequests_FreelancerProfiles_HiredFreelancerId",
                table: "JobRequests");

            migrationBuilder.DropTable(
                name: "ProjectMilestones");

            migrationBuilder.DropIndex(
                name: "IX_JobRequests_HiredFreelancerId",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "HiredAtUtc",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "HiredFreelancerId",
                table: "JobRequests");
        }
    }
}
