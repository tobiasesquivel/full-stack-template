using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TemplateApp.Features.Auth.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUniqueEmailIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP INDEX CONCURRENTLY IF EXISTS auth."UniqueEmailIndex";""", suppressTransaction: true);

            migrationBuilder.CreateIndex(
                name: "UniqueEmailIndex",
                schema: "auth",
                table: "AspNetUsers",
                column: "NormalizedEmail",
                unique: true)
                .Annotation("Npgsql:CreatedConcurrently", true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UniqueEmailIndex",
                schema: "auth",
                table: "AspNetUsers");
        }
    }
}
