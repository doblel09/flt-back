using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ElectronicsBrandName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BrandName",
                schema: "public",
                table: "Products",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            // Los electrónicos que tenían una marca de Ajustes la conservan como texto y dejan de apuntar a ella.
            migrationBuilder.Sql("UPDATE \"public\".\"Products\" SET \"BrandName\" = LEFT((SELECT b.\"Name\" FROM \"public\".\"Brands\" b WHERE b.\"Id\" = \"Products\".\"BrandId\"), 50) WHERE \"Area\" = 'Electronics' AND \"BrandId\" IS NOT NULL;");
            migrationBuilder.Sql("UPDATE \"public\".\"Products\" SET \"BrandId\" = NULL WHERE \"Area\" = 'Electronics';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // La marca escrita no vuelve a una marca de Ajustes: al deshacer se pierde ese dato.
            migrationBuilder.DropColumn(
                name: "BrandName",
                schema: "public",
                table: "Products");
        }
    }
}
