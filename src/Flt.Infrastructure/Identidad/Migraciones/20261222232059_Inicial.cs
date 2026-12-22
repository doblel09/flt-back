using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Identidad.Migraciones
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // El schema se crea de forma explícita aunque aún no haya tablas (el 002 las agrega).
            migrationBuilder.EnsureSchema(name: "identity");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // El schema también aloja el historial de migraciones; no se elimina aquí.
        }
    }
}
