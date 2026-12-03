using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class WorkflowCreationKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreationKey",
                table: "ProjectMilestones",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreationKey",
                table: "JobRequests",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreationKey",
                table: "CustomerEnquiries",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMilestones_JobRequestId_CreationKey",
                table: "ProjectMilestones",
                columns: new[] { "JobRequestId", "CreationKey" },
                unique: true,
                filter: "[CreationKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_JobRequests_CustomerId_CreationKey",
                table: "JobRequests",
                columns: new[] { "CustomerId", "CreationKey" },
                unique: true,
                filter: "[CreationKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerEnquiries_CustomerId_CreationKey",
                table: "CustomerEnquiries",
                columns: new[] { "CustomerId", "CreationKey" },
                unique: true,
                filter: "[CreationKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProjectMilestones_JobRequestId_CreationKey",
                table: "ProjectMilestones");

            migrationBuilder.DropIndex(
                name: "IX_JobRequests_CustomerId_CreationKey",
                table: "JobRequests");

            migrationBuilder.DropIndex(
                name: "IX_CustomerEnquiries_CustomerId_CreationKey",
                table: "CustomerEnquiries");

            migrationBuilder.DropColumn(
                name: "CreationKey",
                table: "ProjectMilestones");

            migrationBuilder.DropColumn(
                name: "CreationKey",
                table: "JobRequests");

            migrationBuilder.DropColumn(
                name: "CreationKey",
                table: "CustomerEnquiries");


        }
    }
}
