using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class ReviewAndRatingSystem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT item.OrderId FROM Reviews AS review
                    INNER JOIN OrderItems AS item ON item.OrderItemId = review.OrderItemId
                    GROUP BY item.OrderId HAVING COUNT(*) > 1)
                    THROW 50001, 'Some existing orders have multiple item reviews. No reviews were removed. Reconcile those duplicates before applying ReviewAndRatingSystem.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews");

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Reviews",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsHidden",
                table: "Reviews",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "OrderId",
                table: "Reviews",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Reviews",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "Reviews",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "Customer review");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "Reviews",
                type: "datetime2",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE review SET OrderId = item.OrderId
                FROM Reviews AS review INNER JOIN OrderItems AS item ON item.OrderItemId = review.OrderItemId;
                """);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_OrderItems_OrderItemId_OrderId",
                table: "OrderItems",
                columns: new[] { "OrderItemId", "OrderId" });

            migrationBuilder.CreateTable(
                name: "ReviewModerations",
                columns: table => new
                {
                    ReviewModerationId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReviewId = table.Column<int>(type: "int", nullable: false),
                    AdminId = table.Column<int>(type: "int", nullable: false),
                    Hidden = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ModeratedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewModerations", x => x.ReviewModerationId);
                    table.ForeignKey(
                        name: "FK_ReviewModerations_Reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalTable: "Reviews",
                        principalColumn: "ReviewId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReviewModerations_Users_AdminId",
                        column: x => x.AdminId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderId",
                table: "Reviews",
                column: "OrderId",
                unique: true,
                filter: "[DeletedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews",
                column: "OrderItemId",
                unique: true,
                filter: "[DeletedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId_OrderId",
                table: "Reviews",
                columns: new[] { "OrderItemId", "OrderId" },
                unique: true,
                filter: "[DeletedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewModerations_AdminId",
                table: "ReviewModerations",
                column: "AdminId");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewModerations_ReviewId",
                table: "ReviewModerations",
                column: "ReviewId");

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId_OrderId",
                table: "Reviews",
                columns: new[] { "OrderItemId", "OrderId" },
                principalTable: "OrderItems",
                principalColumns: new[] { "OrderItemId", "OrderId" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Orders_OrderId",
                table: "Reviews",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT OrderItemId FROM Reviews GROUP BY OrderItemId HAVING COUNT(*) > 1)
                    THROW 50002, 'Rollback would conflict with historical deleted reviews. No reviews were removed. Review the retained records before rolling back.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId_OrderId",
                table: "Reviews");

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Orders_OrderId",
                table: "Reviews");

            migrationBuilder.DropTable(
                name: "ReviewModerations");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderItemId_OrderId",
                table: "Reviews");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_OrderItems_OrderItemId_OrderId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "IsHidden",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "OrderId",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "Reviews");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews",
                column: "OrderItemId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId",
                table: "Reviews",
                column: "OrderItemId",
                principalTable: "OrderItems",
                principalColumn: "OrderItemId",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
