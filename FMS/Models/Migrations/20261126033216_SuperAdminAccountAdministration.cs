using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class SuperAdminAccountAdministration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Role",
                table: "Users");

            migrationBuilder.AddColumn<long>(
                name: "AuthorizationVersion",
                table: "Users",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "AccountAudits",
                columns: table => new
                {
                    AccountAuditId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ActorUserId = table.Column<int>(type: "int", nullable: false),
                    TargetUserId = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PreviousRole = table.Column<int>(type: "int", nullable: false),
                    NewRole = table.Column<int>(type: "int", nullable: false),
                    PreviousStatus = table.Column<int>(type: "int", nullable: false),
                    NewStatus = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountAudits", x => x.AccountAuditId);
                    table.ForeignKey(
                        name: "FK_AccountAudits_Users_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AccountAudits_Users_TargetUserId",
                        column: x => x.TargetUserId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_AccountStatus",
                table: "Users",
                sql: "[AccountStatus] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Role",
                table: "Users",
                sql: "[UserRole] IN (1, 2, 3, 4)");

            migrationBuilder.CreateIndex(
                name: "IX_AccountAudits_ActorUserId",
                table: "AccountAudits",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountAudits_OccurredAtUtc_AccountAuditId",
                table: "AccountAudits",
                columns: new[] { "OccurredAtUtc", "AccountAuditId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountAudits_TargetUserId",
                table: "AccountAudits",
                column: "TargetUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Never silently discard privileged assignments, audit history, or revoked sessions.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [Users] WHERE [UserRole] = 4 OR [AuthorizationVersion] <> 0)
                    OR EXISTS (SELECT 1 FROM [AccountAudits])
                    THROW 51001, 'SuperAdmin rollback requires an explicit data-retention and session-revocation plan. Existing privileged assignments and audit history were preserved.', 1;
                """);

            migrationBuilder.DropTable(
                name: "AccountAudits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_AccountStatus",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_Role",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AuthorizationVersion",
                table: "Users");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_Role",
                table: "Users",
                sql: "[UserRole] IN (1, 2, 3)");
        }
    }
}
