using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    [DbContext(typeof(DB))]
    [Migration("20261118201400_ProjectMilestonePayments")]
    public partial class ProjectMilestonePayments : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PaymentPlan",
                table: "JobRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PaymentAmount",
                table: "ProjectMilestones",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_JobRequests_PaymentPlan",
                table: "JobRequests",
                sql: "[PaymentPlan] IS NULL OR [PaymentPlan] IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProjectMilestones_PaymentAmount",
                table: "ProjectMilestones",
                sql: "[PaymentAmount] IS NULL OR [PaymentAmount] > 0");

            migrationBuilder.CreateTable(
                name: "ProjectPayments",
                columns: table => new
                {
                    ProjectPaymentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobRequestId = table.Column<int>(type: "int", nullable: false),
                    ProjectMilestoneId = table.Column<int>(type: "int", nullable: true),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    FreelancerId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentMethod = table.Column<int>(type: "int", nullable: false),
                    PaymentStatus = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    AttemptNumber = table.Column<int>(type: "int", nullable: false),
                    TransactionReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PaymentDateUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VerifiedByAdminId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectPayments", payment => payment.ProjectPaymentId);
                    table.CheckConstraint("CK_ProjectPayments_Amount", "[Amount] > 0");
                    table.CheckConstraint("CK_ProjectPayments_AttemptNumber", "[AttemptNumber] > 0");
                    table.CheckConstraint(
                        "CK_ProjectPayments_SuccessVerified",
                        "[PaymentStatus] <> 2 OR ([VerifiedAtUtc] IS NOT NULL AND [VerifiedByAdminId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ProjectPayments_JobRequests_JobRequestId",
                        column: payment => payment.JobRequestId,
                        principalTable: "JobRequests",
                        principalColumn: "JobRequestId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectPayments_CustomerProfiles_CustomerId",
                        column: payment => payment.CustomerId,
                        principalTable: "CustomerProfiles",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectPayments_FreelancerProfiles_FreelancerId",
                        column: payment => payment.FreelancerId,
                        principalTable: "FreelancerProfiles",
                        principalColumn: "FreelancerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectPayments_Users_VerifiedByAdminId",
                        column: payment => payment.VerifiedByAdminId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectPayments_JobRequestId_FullProject",
                table: "ProjectPayments",
                column: "JobRequestId",
                unique: true,
                filter: "[ProjectMilestoneId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectPayments_ProjectMilestoneId",
                table: "ProjectPayments",
                column: "ProjectMilestoneId",
                unique: true,
                filter: "[ProjectMilestoneId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectPayments_CustomerId",
                table: "ProjectPayments",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectPayments_FreelancerId",
                table: "ProjectPayments",
                column: "FreelancerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectPayments_VerifiedByAdminId",
                table: "ProjectPayments",
                column: "VerifiedByAdminId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ProjectPayments");
            migrationBuilder.DropCheckConstraint(
                name: "CK_JobRequests_PaymentPlan",
                table: "JobRequests");
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProjectMilestones_PaymentAmount",
                table: "ProjectMilestones");
            migrationBuilder.DropColumn(name: "PaymentPlan", table: "JobRequests");
            migrationBuilder.DropColumn(name: "PaymentAmount", table: "ProjectMilestones");
        }
    }
}
