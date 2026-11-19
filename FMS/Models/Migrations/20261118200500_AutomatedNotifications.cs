using System;
using FMS.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    [DbContext(typeof(DB))]
    [Migration("20261118200500_AutomatedNotifications")]
    public partial class AutomatedNotifications : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProjectMilestones_Status",
                table: "ProjectMilestones");

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "Notifications",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RelatedProjectId",
                table: "Notifications",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RelatedOrderId",
                table: "Notifications",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EventKey",
                table: "Notifications",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE [Notifications]
                SET [Title] = CASE [NotificationType]
                    WHEN 1 THEN N'Order notification'
                    WHEN 2 THEN N'Payment notification'
                    WHEN 3 THEN N'Message notification'
                    ELSE N'Notification'
                    END,
                    [EventKey] = CONCAT(N'legacy:', [NotificationId]);
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Title",
                table: "Notifications",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "EventKey",
                table: "Notifications",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Content",
                table: "Notifications",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(2000)",
                oldMaxLength: 2000);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_EventKey",
                table: "Notifications",
                column: "EventKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RelatedOrderId",
                table: "Notifications",
                column: "RelatedOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RelatedProjectId",
                table: "Notifications",
                column: "RelatedProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_UserId_IsRead_CreatedDate",
                table: "Notifications",
                columns: new[] { "UserId", "IsRead", "CreatedDate" });

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_Orders_RelatedOrderId",
                table: "Notifications",
                column: "RelatedOrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_JobRequests_RelatedProjectId",
                table: "Notifications",
                column: "RelatedProjectId",
                principalTable: "JobRequests",
                principalColumn: "JobRequestId",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProjectMilestones_Status",
                table: "ProjectMilestones",
                sql: "[Status] IN (1, 2, 3, 4, 5, 6)");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_Orders_RelatedOrderId",
                table: "Notifications");

            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_JobRequests_RelatedProjectId",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_EventKey",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_RelatedOrderId",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_RelatedProjectId",
                table: "Notifications");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_UserId_IsRead_CreatedDate",
                table: "Notifications");

            migrationBuilder.DropColumn(name: "Title", table: "Notifications");
            migrationBuilder.DropColumn(name: "RelatedProjectId", table: "Notifications");
            migrationBuilder.DropColumn(name: "RelatedOrderId", table: "Notifications");
            migrationBuilder.DropColumn(name: "EventKey", table: "Notifications");

            migrationBuilder.AlterColumn<string>(
                name: "Content",
                table: "Notifications",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(4000)",
                oldMaxLength: 4000);

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProjectMilestones_Status",
                table: "ProjectMilestones");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProjectMilestones_Status",
                table: "ProjectMilestones",
                sql: "[Status] IN (1, 2, 3, 4)");
        }
    }
}
