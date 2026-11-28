using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TemplateApp.Features.Users.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TranslateAccountClosureStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE users."AccountClosureSagas" SET "State" = 'Holding' WHERE "State" = 'HoldingTasks';
                UPDATE users."AccountClosureSagas" SET "State" = 'Releasing' WHERE "State" = 'ReleasingTasks';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE users."AccountClosureSagas" SET "State" = 'HoldingTasks' WHERE "State" = 'Holding';
                UPDATE users."AccountClosureSagas" SET "State" = 'ReleasingTasks' WHERE "State" = 'Releasing';
                """);
        }
    }
}
