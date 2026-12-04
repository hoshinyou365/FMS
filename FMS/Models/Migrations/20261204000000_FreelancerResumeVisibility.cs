using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FMS.Models.Migrations;

[DbContext(typeof(DB))]
[Migration("20261204000000_FreelancerResumeVisibility")]
public sealed class FreelancerResumeVisibility : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "ResumeIsPublic", table: "FreelancerProfiles", type: "bit",
            nullable: false, defaultValue: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "ResumeIsPublic", table: "FreelancerProfiles");
    }
}
