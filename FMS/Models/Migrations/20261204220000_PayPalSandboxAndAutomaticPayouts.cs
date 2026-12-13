using Microsoft.EntityFrameworkCore.Migrations;

namespace FMS.Models.Migrations;

public partial class PayPalSandboxAndAutomaticPayouts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PayPalPayoutEmail", table: "FreelancerProfiles", type: "nvarchar(254)", maxLength: 254, nullable: true);

        migrationBuilder.AddColumn<decimal>(name: "PlatformCommission", table: "ProjectPayments", type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "FreelancerNetAmount", table: "ProjectPayments", type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
        migrationBuilder.AddColumn<string>(name: "CurrencyCode", table: "ProjectPayments", type: "nvarchar(3)", maxLength: 3, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayPalOrderId", table: "ProjectPayments", type: "nvarchar(80)", maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayPalCaptureId", table: "ProjectPayments", type: "nvarchar(80)", maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayPalPayoutBatchId", table: "ProjectPayments", type: "nvarchar(80)", maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayPalPayoutItemId", table: "ProjectPayments", type: "nvarchar(80)", maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayPalSenderBatchId", table: "ProjectPayments", type: "nvarchar(80)", maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayPalReceiverEmail", table: "ProjectPayments", type: "nvarchar(254)", maxLength: 254, nullable: true);
        migrationBuilder.AddColumn<int>(name: "PayoutStatus", table: "ProjectPayments", type: "int", nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "PayoutSubmittedAtUtc", table: "ProjectPayments", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "PayoutCompletedAtUtc", table: "ProjectPayments", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayoutFailureReason", table: "ProjectPayments", type: "nvarchar(1000)", maxLength: 1000, nullable: true);

        migrationBuilder.DropCheckConstraint(name: "CK_ProjectPayments_SuccessVerified", table: "ProjectPayments");
        migrationBuilder.AddCheckConstraint(
            name: "CK_ProjectPayments_SuccessVerified",
            table: "ProjectPayments",
            sql: "[PaymentStatus] <> 2 OR ([VerifiedAtUtc] IS NOT NULL AND ([VerifiedByAdminId] IS NOT NULL OR [PayPalCaptureId] IS NOT NULL))");

        migrationBuilder.CreateIndex(name: "IX_ProjectPayments_PayPalOrderId", table: "ProjectPayments", column: "PayPalOrderId", unique: true, filter: "[PayPalOrderId] IS NOT NULL");
        migrationBuilder.CreateIndex(name: "IX_ProjectPayments_PayPalCaptureId", table: "ProjectPayments", column: "PayPalCaptureId", unique: true, filter: "[PayPalCaptureId] IS NOT NULL");
        migrationBuilder.CreateIndex(name: "IX_ProjectPayments_PayPalSenderBatchId", table: "ProjectPayments", column: "PayPalSenderBatchId", unique: true, filter: "[PayPalSenderBatchId] IS NOT NULL");
        migrationBuilder.CreateIndex(name: "IX_ProjectPayments_PayPalPayoutBatchId", table: "ProjectPayments", column: "PayPalPayoutBatchId");
        migrationBuilder.CreateIndex(name: "IX_ProjectPayments_PayPalPayoutItemId", table: "ProjectPayments", column: "PayPalPayoutItemId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_ProjectPayments_PayPalOrderId", table: "ProjectPayments");
        migrationBuilder.DropIndex(name: "IX_ProjectPayments_PayPalCaptureId", table: "ProjectPayments");
        migrationBuilder.DropIndex(name: "IX_ProjectPayments_PayPalSenderBatchId", table: "ProjectPayments");
        migrationBuilder.DropIndex(name: "IX_ProjectPayments_PayPalPayoutBatchId", table: "ProjectPayments");
        migrationBuilder.DropIndex(name: "IX_ProjectPayments_PayPalPayoutItemId", table: "ProjectPayments");
        migrationBuilder.DropCheckConstraint(name: "CK_ProjectPayments_SuccessVerified", table: "ProjectPayments");
        migrationBuilder.AddCheckConstraint(
            name: "CK_ProjectPayments_SuccessVerified",
            table: "ProjectPayments",
            sql: "[PaymentStatus] <> 2 OR ([VerifiedAtUtc] IS NOT NULL AND [VerifiedByAdminId] IS NOT NULL)");

        migrationBuilder.DropColumn(name: "PayPalPayoutEmail", table: "FreelancerProfiles");
        migrationBuilder.DropColumn(name: "PlatformCommission", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "FreelancerNetAmount", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "CurrencyCode", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayPalOrderId", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayPalCaptureId", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayPalPayoutBatchId", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayPalPayoutItemId", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayPalSenderBatchId", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayPalReceiverEmail", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayoutStatus", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayoutSubmittedAtUtc", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayoutCompletedAtUtc", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayoutFailureReason", table: "ProjectPayments");
    }

}
