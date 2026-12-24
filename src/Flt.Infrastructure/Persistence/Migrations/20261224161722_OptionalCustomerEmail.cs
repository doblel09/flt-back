using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OptionalCustomerEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Customers_NormalizedEmail",
                schema: "public",
                table: "Customers");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedPhone",
                schema: "public",
                table: "Customers",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            // Los clientes que ya existen: su teléfono se guardó siempre en las 10 cifras (vacío si se anonimizó).
            migrationBuilder.Sql("UPDATE \"public\".\"Customers\" SET \"NormalizedPhone\" = \"Phone\";");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_NormalizedEmail",
                schema: "public",
                table: "Customers",
                column: "NormalizedEmail",
                unique: true,
                filter: "\"NormalizedEmail\" <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_NormalizedPhone",
                schema: "public",
                table: "Customers",
                column: "NormalizedPhone");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Antes de esta migración el correo era único y obligatorio: los clientes sin correo reciben uno propio e inexistente
            // (dominio .invalid) para que el índice único se pueda volver a crear.
            migrationBuilder.Sql("UPDATE \"public\".\"Customers\" SET \"Email\" = 'sin-correo-' || \"Id\" || '@datos-borrados.invalid', \"NormalizedEmail\" = 'sin-correo-' || \"Id\" || '@datos-borrados.invalid' WHERE \"NormalizedEmail\" = '';");

            migrationBuilder.DropIndex(
                name: "IX_Customers_NormalizedEmail",
                schema: "public",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_NormalizedPhone",
                schema: "public",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "NormalizedPhone",
                schema: "public",
                table: "Customers");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_NormalizedEmail",
                schema: "public",
                table: "Customers",
                column: "NormalizedEmail",
                unique: true);
        }
    }
}
