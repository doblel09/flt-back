using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PickupAtUtc",
                schema: "public",
                table: "Orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PickupPointId",
                schema: "public",
                table: "Orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickupBookings_OrderId",
                schema: "public",
                table: "PickupBookings",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PickupPointId",
                schema: "public",
                table: "Orders",
                column: "PickupPointId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_Type_Status_PickupAtUtc",
                schema: "public",
                table: "Orders",
                columns: new[] { "Type", "Status", "PickupAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_PickupPoints_PickupPointId",
                schema: "public",
                table: "Orders",
                column: "PickupPointId",
                principalSchema: "public",
                principalTable: "PickupPoints",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PickupBookings_Orders_OrderId",
                schema: "public",
                table: "PickupBookings",
                column: "OrderId",
                principalSchema: "public",
                principalTable: "Orders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Orders_PickupPoints_PickupPointId",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropForeignKey(
                name: "FK_PickupBookings_Orders_OrderId",
                schema: "public",
                table: "PickupBookings");

            migrationBuilder.DropIndex(
                name: "IX_PickupBookings_OrderId",
                schema: "public",
                table: "PickupBookings");

            migrationBuilder.DropIndex(
                name: "IX_Orders_PickupPointId",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_Type_Status_PickupAtUtc",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PickupAtUtc",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PickupPointId",
                schema: "public",
                table: "Orders");
        }
    }
}
