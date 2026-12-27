using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flt.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVisitorLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VisitorId",
                schema: "public",
                table: "SlotHolds",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UploadedByVisitor",
                schema: "public",
                table: "Files",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SlotHolds_Area_VisitorId",
                schema: "public",
                table: "SlotHolds",
                columns: new[] { "Area", "VisitorId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SlotHolds_Area_VisitorId",
                schema: "public",
                table: "SlotHolds");

            migrationBuilder.DropColumn(
                name: "VisitorId",
                schema: "public",
                table: "SlotHolds");

            migrationBuilder.DropColumn(
                name: "UploadedByVisitor",
                schema: "public",
                table: "Files");
        }
    }
}
