using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TemplateApp.Features.Users.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountClosureParticipants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "Attempt",
                schema: "users",
                table: "AccountClosureSagas",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<List<string>>(
                name: "Awaiting",
                schema: "users",
                table: "AccountClosureSagas",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<List<string>>(
                name: "Participants",
                schema: "users",
                table: "AccountClosureSagas",
                type: "text[]",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Attempt",
                schema: "users",
                table: "AccountClosureSagas");

            migrationBuilder.DropColumn(
                name: "Awaiting",
                schema: "users",
                table: "AccountClosureSagas");

            migrationBuilder.DropColumn(
                name: "Participants",
                schema: "users",
                table: "AccountClosureSagas");
        }
    }
}
