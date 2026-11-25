using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class ReciprocalProjectReviewsAndFinalSubmission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reviews_JobRequestId",
                table: "Reviews");

            migrationBuilder.AddColumn<int>(
                name: "AuthorUserId",
                table: "Reviews",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinalSubmittedAtUtc",
                table: "JobRequests",
                type: "datetime2",
                nullable: true);

            migrationBuilder.Sql("UPDATE Reviews SET AuthorUserId = CustomerId;");
            migrationBuilder.Sql("""
                UPDATE job
                SET FinalSubmittedAtUtc = COALESCE(
                    (SELECT MAX(milestone.UpdatedAtUtc)
                     FROM ProjectMilestones AS milestone
                     WHERE milestone.JobRequestId = job.JobRequestId),
                    job.HiredAtUtc,
                    job.CreatedAtUtc,
                    SYSUTCDATETIME())
                FROM JobRequests AS job
                WHERE job.Status = 2
                    AND job.HiredFreelancerId IS NOT NULL
                    AND EXISTS (
                        SELECT 1 FROM ProjectMilestones AS milestone
                        WHERE milestone.JobRequestId = job.JobRequestId
                            AND milestone.Status <> 4)
                    AND NOT EXISTS (
                        SELECT 1 FROM ProjectMilestones AS milestone
                        WHERE milestone.JobRequestId = job.JobRequestId
                            AND milestone.Status NOT IN (3, 4, 5));
                """);

            migrationBuilder.AlterColumn<int>(
                name: "AuthorUserId",
                table: "Reviews",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_AuthorUserId",
                table: "Reviews",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_JobRequestId_AuthorUserId",
                table: "Reviews",
                columns: new[] { "JobRequestId", "AuthorUserId" },
                unique: true,
                filter: "[JobRequestId] IS NOT NULL AND [DeletedAtUtc] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Users_AuthorUserId",
                table: "Reviews",
                column: "AuthorUserId",
                principalTable: "Users",
                principalColumn: "UserID",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT JobRequestId
                    FROM Reviews
                    WHERE JobRequestId IS NOT NULL AND DeletedAtUtc IS NULL
                    GROUP BY JobRequestId
                    HAVING COUNT(*) > 1)
                    THROW 50003, 'Rollback would conflict with reciprocal project reviews. No reviews were removed.', 1;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Users_AuthorUserId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_AuthorUserId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_JobRequestId_AuthorUserId",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "FinalSubmittedAtUtc",
                table: "JobRequests");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_JobRequestId",
                table: "Reviews",
                column: "JobRequestId",
                unique: true,
                filter: "[JobRequestId] IS NOT NULL AND [DeletedAtUtc] IS NULL");
        }
    }
}
