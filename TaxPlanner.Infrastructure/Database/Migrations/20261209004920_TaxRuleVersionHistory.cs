using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxPlanner.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class TaxRuleVersionHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TaxRuleVersionChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    ChangedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    PreviousVersion = table.Column<string>(type: "TEXT", nullable: true),
                    SelectedVersion = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaxRuleVersionChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TaxRuleVersionChanges_TaxRuleSets_TaxYear_SelectedVersion",
                        columns: x => new { x.TaxYear, x.SelectedVersion },
                        principalTable: "TaxRuleSets",
                        principalColumns: new[] { "TaxYear", "Version" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TaxRuleVersionChanges_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TaxRuleVersionChanges_TaxYear_SelectedVersion",
                table: "TaxRuleVersionChanges",
                columns: new[] { "TaxYear", "SelectedVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_TaxRuleVersionChanges_UserId_TaxYear",
                table: "TaxRuleVersionChanges",
                columns: new[] { "UserId", "TaxYear" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TaxRuleVersionChanges");
        }
    }
}
