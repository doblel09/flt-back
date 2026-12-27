using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHoldAddressHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 028.95: las direcciones que 028.9 guardó en claro no se conservan; desde ahora se guarda el hash con clave.
            migrationBuilder.Sql(@"UPDATE public.""Files"" SET ""UploadedByVisitor"" = NULL WHERE ""UploadedByVisitor"" IS NOT NULL;");

            migrationBuilder.AddColumn<string>(
                name: "AddressHash",
                schema: "public",
                table: "SlotHolds",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SlotHolds_Area_AddressHash",
                schema: "public",
                table: "SlotHolds",
                columns: new[] { "Area", "AddressHash" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SlotHolds_Area_AddressHash",
                schema: "public",
                table: "SlotHolds");

            migrationBuilder.DropColumn(
                name: "AddressHash",
                schema: "public",
                table: "SlotHolds");
        }
    }
}
