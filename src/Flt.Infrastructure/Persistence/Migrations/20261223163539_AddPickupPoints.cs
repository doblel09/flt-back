using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPickupPoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Desde ahora las horas de electrónicos son de un punto (DIS-03). Las que no tenían punto no se pueden asignar a ninguno.
            migrationBuilder.Sql("DELETE FROM public.\"AvailabilityBlocks\" WHERE \"Area\" = 'Electronics';");

            migrationBuilder.DropIndex(
                name: "IX_AvailabilityBlocks_Area_Date_Start",
                schema: "public",
                table: "AvailabilityBlocks");

            migrationBuilder.AddColumn<Guid>(
                name: "PickupPointId",
                schema: "public",
                table: "AvailabilityBlocks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PickupPoints",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    HourlyCapacity = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupPoints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PickupBookings",
                schema: "public",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PickupPointId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    HeldUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupBookings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PickupBookings_PickupPoints_PickupPointId",
                        column: x => x.PickupPointId,
                        principalSchema: "public",
                        principalTable: "PickupPoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AvailabilityBlocks_Area_PickupPointId_Date_Start",
                schema: "public",
                table: "AvailabilityBlocks",
                columns: new[] { "Area", "PickupPointId", "Date", "Start" });

            migrationBuilder.CreateIndex(
                name: "IX_AvailabilityBlocks_PickupPointId",
                schema: "public",
                table: "AvailabilityBlocks",
                column: "PickupPointId");

            migrationBuilder.CreateIndex(
                name: "IX_PickupBookings_PickupPointId_StartUtc",
                schema: "public",
                table: "PickupBookings",
                columns: new[] { "PickupPointId", "StartUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_AvailabilityBlocks_PickupPoints_PickupPointId",
                schema: "public",
                table: "AvailabilityBlocks",
                column: "PickupPointId",
                principalSchema: "public",
                principalTable: "PickupPoints",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AvailabilityBlocks_PickupPoints_PickupPointId",
                schema: "public",
                table: "AvailabilityBlocks");

            migrationBuilder.DropTable(
                name: "PickupBookings",
                schema: "public");

            migrationBuilder.DropTable(
                name: "PickupPoints",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "IX_AvailabilityBlocks_Area_PickupPointId_Date_Start",
                schema: "public",
                table: "AvailabilityBlocks");

            migrationBuilder.DropIndex(
                name: "IX_AvailabilityBlocks_PickupPointId",
                schema: "public",
                table: "AvailabilityBlocks");

            migrationBuilder.DropColumn(
                name: "PickupPointId",
                schema: "public",
                table: "AvailabilityBlocks");

            migrationBuilder.CreateIndex(
                name: "IX_AvailabilityBlocks_Area_Date_Start",
                schema: "public",
                table: "AvailabilityBlocks",
                columns: new[] { "Area", "Date", "Start" });
        }
    }
}
