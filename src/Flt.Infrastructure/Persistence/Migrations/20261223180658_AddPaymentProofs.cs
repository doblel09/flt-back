using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentProofs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ProofId",
                schema: "public",
                table: "Payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PaymentProofs",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RejectionReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    VerifiedById = table.Column<Guid>(type: "uuid", nullable: true),
                    VerifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UploadedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentProofs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentProofs_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "public",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ProofId",
                schema: "public",
                table: "Payments",
                column: "ProofId",
                unique: true,
                filter: "\"ProofId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentProofs_OrderId",
                schema: "public",
                table: "PaymentProofs",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentProofs_OrderId_Approved",
                schema: "public",
                table: "PaymentProofs",
                column: "OrderId",
                unique: true,
                filter: "\"Status\" = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentProofs_OrderId_Pending",
                schema: "public",
                table: "PaymentProofs",
                column: "OrderId",
                unique: true,
                filter: "\"Status\" = 'PendingReview'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentProofs",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_Payments_ProofId",
                schema: "public",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ProofId",
                schema: "public",
                table: "Payments");
        }
    }
}
