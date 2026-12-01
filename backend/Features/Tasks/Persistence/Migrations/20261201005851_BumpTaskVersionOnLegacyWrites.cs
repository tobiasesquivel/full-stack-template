using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TemplateApp.Features.Tasks.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BumpTaskVersionOnLegacyWrites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION tasks.bump_task_version_on_legacy_write() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW."Version" = OLD."Version" THEN
                        NEW."Version" := OLD."Version" + 1;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                CREATE TRIGGER "TaskItems_BumpVersionOnLegacyWrite"
                BEFORE UPDATE ON tasks."TaskItems"
                FOR EACH ROW EXECUTE FUNCTION tasks.bump_task_version_on_legacy_write();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER "TaskItems_BumpVersionOnLegacyWrite" ON tasks."TaskItems";
                DROP FUNCTION tasks.bump_task_version_on_legacy_write();
                """);
        }
    }
}
