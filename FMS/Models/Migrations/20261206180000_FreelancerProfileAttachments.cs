using FMS.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FMS.Models.Migrations;

[DbContext(typeof(DB))]
[Migration("20261206180000_FreelancerProfileAttachments")]
public sealed partial class FreelancerProfileAttachments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FreelancerProfileAttachments",
            columns: table => new
            {
                FreelancerProfileAttachmentId = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                FreelancerId = table.Column<int>(type: "int", nullable: false),
                PrivateFileId = table.Column<int>(type: "int", nullable: false),
                UploadedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FreelancerProfileAttachments", x => x.FreelancerProfileAttachmentId);
                table.ForeignKey(
                    name: "FK_FreelancerProfileAttachments_FreelancerProfiles_FreelancerId",
                    column: x => x.FreelancerId,
                    principalTable: "FreelancerProfiles",
                    principalColumn: "FreelancerId",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_FreelancerProfileAttachments_PrivateFiles_PrivateFileId",
                    column: x => x.PrivateFileId,
                    principalTable: "PrivateFiles",
                    principalColumn: "PrivateFileId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FreelancerProfileAttachments_PrivateFileId",
            table: "FreelancerProfileAttachments",
            column: "PrivateFileId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FreelancerProfileAttachments_FreelancerId_UploadedAtUtc",
            table: "FreelancerProfileAttachments",
            columns: new[] { "FreelancerId", "UploadedAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "FreelancerProfileAttachments");
    }
}
