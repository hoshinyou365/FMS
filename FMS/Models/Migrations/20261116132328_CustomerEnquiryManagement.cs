using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class CustomerEnquiryManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CustomerEnquiries",
                columns: table => new
                {
                    CustomerEnquiryId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", maxLength: 5000, nullable: false),
                    Category = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerEnquiries", x => x.CustomerEnquiryId);
                    table.CheckConstraint("CK_CustomerEnquiries_Category", "[Category] IN (1, 2, 3, 4, 5)");
                    table.CheckConstraint("CK_CustomerEnquiries_Priority", "[Priority] IN (1, 2, 3)");
                    table.CheckConstraint("CK_CustomerEnquiries_Status", "[Status] IN (1, 2, 3, 4)");
                    table.ForeignKey(
                        name: "FK_CustomerEnquiries_Users_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EnquiryReplies",
                columns: table => new
                {
                    EnquiryReplyId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerEnquiryId = table.Column<int>(type: "int", nullable: false),
                    AuthorId = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", maxLength: 5000, nullable: false),
                    IsStaffReply = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnquiryReplies", x => x.EnquiryReplyId);
                    table.ForeignKey(
                        name: "FK_EnquiryReplies_CustomerEnquiries_CustomerEnquiryId",
                        column: x => x.CustomerEnquiryId,
                        principalTable: "CustomerEnquiries",
                        principalColumn: "CustomerEnquiryId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EnquiryReplies_Users_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerEnquiries_CustomerId_UpdatedAtUtc",
                table: "CustomerEnquiries",
                columns: new[] { "CustomerId", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerEnquiries_Status_UpdatedAtUtc",
                table: "CustomerEnquiries",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_EnquiryReplies_AuthorId",
                table: "EnquiryReplies",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_EnquiryReplies_CustomerEnquiryId",
                table: "EnquiryReplies",
                column: "CustomerEnquiryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EnquiryReplies");

            migrationBuilder.DropTable(
                name: "CustomerEnquiries");
        }
    }
}
