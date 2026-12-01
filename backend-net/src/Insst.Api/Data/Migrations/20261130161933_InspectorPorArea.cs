using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Insst.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InspectorPorArea : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "area_directorio",
                table: "personal",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "inspector_origen",
                table: "personal",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "area_directorio",
                table: "personal");

            migrationBuilder.DropColumn(
                name: "inspector_origen",
                table: "personal");
        }
    }
}
