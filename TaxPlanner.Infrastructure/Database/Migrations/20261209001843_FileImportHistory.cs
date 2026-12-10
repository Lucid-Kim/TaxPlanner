using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxPlanner.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class FileImportHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportHistories_UserId_TaxYear",
                table: "ImportHistories");

            migrationBuilder.AddColumn<int>(
                name: "DataKind",
                table: "ImportHistories",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provenance",
                table: "ImportHistories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReversedAtUtc",
                table: "ImportHistories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UndoDocument",
                table: "ImportHistories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportHistories_UserId_TaxYear_DataKind_ContentHash",
                table: "ImportHistories",
                columns: new[] { "UserId", "TaxYear", "DataKind", "ContentHash" },
                unique: true,
                filter: "\"ReversedAtUtc\" IS NULL AND \"DataKind\" IS NOT NULL AND \"ContentHash\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ImportHistories_UserId_TaxYear_DataKind_ContentHash",
                table: "ImportHistories");

            migrationBuilder.DropColumn(
                name: "DataKind",
                table: "ImportHistories");

            migrationBuilder.DropColumn(
                name: "Provenance",
                table: "ImportHistories");

            migrationBuilder.DropColumn(
                name: "ReversedAtUtc",
                table: "ImportHistories");

            migrationBuilder.DropColumn(
                name: "UndoDocument",
                table: "ImportHistories");

            migrationBuilder.CreateIndex(
                name: "IX_ImportHistories_UserId_TaxYear",
                table: "ImportHistories",
                columns: new[] { "UserId", "TaxYear" });
        }
    }
}
