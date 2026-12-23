using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDataErasure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAtUtc",
                schema: "public",
                table: "Orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DataErasedAtUtc",
                schema: "public",
                table: "Orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_ClosedAtUtc",
                schema: "public",
                table: "Orders",
                column: "ClosedAtUtc");

            // Las órdenes que ya estaban cerradas o canceladas no guardaban su fecha: sin esto nunca entrarían al borrado a los 60 días.
            // Se usa su última fecha conocida (creación, fin de la cita o último pago).
            migrationBuilder.Sql("""
                UPDATE public."Orders" o
                SET "ClosedAtUtc" = GREATEST(
                    o."CreatedAtUtc",
                    COALESCE((SELECT MAX(a."EndUtc") FROM public."Appointments" a WHERE a."OrderId" = o."Id"), o."CreatedAtUtc"),
                    COALESCE((SELECT MAX(p."CreatedAtUtc") FROM public."Payments" p WHERE p."OrderId" = o."Id"), o."CreatedAtUtc"))
                WHERE o."Status" IN ('Closed', 'Cancelled') AND o."ClosedAtUtc" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_ClosedAtUtc",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ClosedAtUtc",
                schema: "public",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DataErasedAtUtc",
                schema: "public",
                table: "Orders");
        }
    }
}
