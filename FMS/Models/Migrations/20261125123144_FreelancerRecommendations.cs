using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class FreelancerRecommendations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "JobRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExpectedDays",
                table: "JobRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinimumBudget",
                table: "JobRequests",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PreferredExperienceLevel",
                table: "JobRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequireAllSkills",
                table: "JobRequests",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RequiredLanguages",
                table: "JobRequests",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequiredSkills",
                table: "JobRequests",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequiredTimeZoneId",
                table: "JobRequests",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "StrictBudget",
                table: "JobRequests",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "StrictDeadline",
                table: "JobRequests",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ExperienceLevel",
                table: "FreelancerProfiles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Languages",
                table: "FreelancerProfiles",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TimeZoneId",
                table: "FreelancerProfiles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobRequests_CategoryId",
                table: "JobRequests",
                column: "CategoryId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_JobRequests_RecommendationCriteria",
                table: "JobRequests",
                sql: "([MinimumBudget] IS NULL OR ([MinimumBudget] >= 0 AND [Budget] IS NOT NULL AND [MinimumBudget] <= [Budget])) AND ([ExpectedDays] IS NULL OR [ExpectedDays] BETWEEN 1 AND 3650) AND ([PreferredExperienceLevel] IS NULL OR [PreferredExperienceLevel] IN (1, 2, 3))");

            migrationBuilder.AddForeignKey(
                name: "FK_JobRequests_Categories_CategoryId",
                table: "JobRequests",
                column: "CategoryId",
                principalTable: "Categories",
                principalColumn: "CategoryId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_JobRequests_Categories_CategoryId",
                table: "JobRequests");

            migrationBuilder.DropIndex(
                name: "IX_JobRequests_CategoryId",
                table: "JobRequests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_JobRequests_RecommendationCriteria",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "ExpectedDays",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "MinimumBudget",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "PreferredExperienceLevel",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "RequireAllSkills",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "RequiredLanguages",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "RequiredSkills",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "RequiredTimeZoneId",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "StrictBudget",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "StrictDeadline",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "ExperienceLevel",
                table: "FreelancerProfiles");

            migrationBuilder.DropColumn(
                name: "Languages",
                table: "FreelancerProfiles");

            migrationBuilder.DropColumn(
                name: "TimeZoneId",
                table: "FreelancerProfiles");
        }
    }
}
