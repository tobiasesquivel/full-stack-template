using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TemplateApp.Features.Projects.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BumpProjectVersionOnLegacyWrites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION projects.bump_project_version_on_legacy_write() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW."Version" = OLD."Version" THEN
                        NEW."Version" := OLD."Version" + 1;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                CREATE TRIGGER "Projects_BumpVersionOnLegacyWrite"
                BEFORE UPDATE ON projects."Projects"
                FOR EACH ROW EXECUTE FUNCTION projects.bump_project_version_on_legacy_write();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER "Projects_BumpVersionOnLegacyWrite" ON projects."Projects";
                DROP FUNCTION projects.bump_project_version_on_legacy_write();
                """);
        }
    }
}
