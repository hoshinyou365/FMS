using Microsoft.EntityFrameworkCore.Migrations;

namespace FMS.Models.Migrations;

public partial class DuitNowManualVerificationAndAdminPayoutChoice : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "DuitNowQrStorageName", table: "FreelancerProfiles", type: "nvarchar(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(name: "DuitNowQrFileName", table: "FreelancerProfiles", type: "nvarchar(255)", maxLength: 255, nullable: true);
        migrationBuilder.AddColumn<string>(name: "ManualReceiptStorageName", table: "ProjectPayments", type: "nvarchar(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(name: "ManualReceiptFileName", table: "ProjectPayments", type: "nvarchar(255)", maxLength: 255, nullable: true);
        migrationBuilder.AddColumn<int>(name: "PayoutMethod", table: "ProjectPayments", type: "int", nullable: true);
        migrationBuilder.AddColumn<string>(name: "PayoutTransactionReference", table: "ProjectPayments", type: "nvarchar(200)", maxLength: 200, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "DuitNowQrStorageName", table: "FreelancerProfiles");
        migrationBuilder.DropColumn(name: "DuitNowQrFileName", table: "FreelancerProfiles");
        migrationBuilder.DropColumn(name: "ManualReceiptStorageName", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "ManualReceiptFileName", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayoutMethod", table: "ProjectPayments");
        migrationBuilder.DropColumn(name: "PayoutTransactionReference", table: "ProjectPayments");
    }
}
