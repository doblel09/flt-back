using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DraftId",
                schema: "public",
                table: "Orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UploadConversationId",
                schema: "public",
                table: "Files",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UploadedByApiKeyId",
                schema: "public",
                table: "Files",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrderDrafts",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ContentJson = table.Column<string>(type: "text", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ApiKeyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RequestedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderDrafts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_DraftId",
                schema: "public",
                table: "Orders",
                column: "DraftId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderDrafts_ApiKeyId_ConversationId_Status",
                schema: "public",
                table: "OrderDrafts",
                columns: new[] { "ApiKeyId", "ConversationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderDrafts_ApiKeyId_IdempotencyKey",
                schema: "public",
                table: "OrderDrafts",
                columns: new[] { "ApiKeyId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderDrafts_ExpiresAtUtc",
                schema: "public",
                table: "OrderDrafts",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_OrderDrafts_TokenHash",
                schema: "public",
                table: "OrderDrafts",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderDrafts",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_Orders_DraftId",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DraftId",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "UploadConversationId",
                schema: "public",
                table: "Files");

            migrationBuilder.DropColumn(
                name: "UploadedByApiKeyId",
                schema: "public",
                table: "Files");
        }
    }
}
