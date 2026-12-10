using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxPlanner.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class HouseholdAllocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HouseholdMembers",
                columns: table => new
                {
                    HouseholdId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    ConfirmedNoIncome = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HouseholdMembers", x => new { x.HouseholdId, x.TaxYear, x.UserId });
                    table.CheckConstraint("CK_HouseholdMembers_Role", "(\"Role\" = 0 AND \"UserId\" = \"OwnerUserId\") OR (\"Role\" = 1 AND \"UserId\" <> \"OwnerUserId\")");
                    table.ForeignKey(
                        name: "FK_HouseholdMembers_Households_OwnerUserId_TaxYear_HouseholdId",
                        columns: x => new { x.OwnerUserId, x.TaxYear, x.HouseholdId },
                        principalTable: "Households",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HouseholdMembers_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SharedHouseholdDependents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    HouseholdId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    PrimaryUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PrimaryFamilyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SpouseUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SpouseFamilyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    NoExternalClaimConfirmed = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SharedHouseholdDependents", x => x.Id);
                    table.CheckConstraint("CK_SharedHouseholdDependents_DistinctUsers", "\"PrimaryUserId\" <> \"SpouseUserId\"");
                    table.ForeignKey(
                        name: "FK_SharedHouseholdDependents_FamilyMembers_PrimaryUserId_TaxYear_PrimaryFamilyId",
                        columns: x => new { x.PrimaryUserId, x.TaxYear, x.PrimaryFamilyId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SharedHouseholdDependents_FamilyMembers_SpouseUserId_TaxYear_SpouseFamilyId",
                        columns: x => new { x.SpouseUserId, x.TaxYear, x.SpouseFamilyId },
                        principalTable: "FamilyMembers",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SharedHouseholdDependents_HouseholdMembers_HouseholdId_TaxYear_PrimaryUserId",
                        columns: x => new { x.HouseholdId, x.TaxYear, x.PrimaryUserId },
                        principalTable: "HouseholdMembers",
                        principalColumns: new[] { "HouseholdId", "TaxYear", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SharedHouseholdDependents_HouseholdMembers_HouseholdId_TaxYear_SpouseUserId",
                        columns: x => new { x.HouseholdId, x.TaxYear, x.SpouseUserId },
                        principalTable: "HouseholdMembers",
                        principalColumns: new[] { "HouseholdId", "TaxYear", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SharedHouseholdDependents_Households_PrimaryUserId_TaxYear_HouseholdId",
                        columns: x => new { x.PrimaryUserId, x.TaxYear, x.HouseholdId },
                        principalTable: "Households",
                        principalColumns: new[] { "UserId", "TaxYear", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdMembers_HouseholdId_Role",
                table: "HouseholdMembers",
                columns: new[] { "HouseholdId", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdMembers_OwnerUserId_TaxYear_HouseholdId",
                table: "HouseholdMembers",
                columns: new[] { "OwnerUserId", "TaxYear", "HouseholdId" });

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdMembers_UserId_TaxYear",
                table: "HouseholdMembers",
                columns: new[] { "UserId", "TaxYear" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SharedHouseholdDependents_HouseholdId_PrimaryFamilyId",
                table: "SharedHouseholdDependents",
                columns: new[] { "HouseholdId", "PrimaryFamilyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SharedHouseholdDependents_HouseholdId_SpouseFamilyId",
                table: "SharedHouseholdDependents",
                columns: new[] { "HouseholdId", "SpouseFamilyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SharedHouseholdDependents_HouseholdId_TaxYear_PrimaryUserId",
                table: "SharedHouseholdDependents",
                columns: new[] { "HouseholdId", "TaxYear", "PrimaryUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_SharedHouseholdDependents_HouseholdId_TaxYear_SpouseUserId",
                table: "SharedHouseholdDependents",
                columns: new[] { "HouseholdId", "TaxYear", "SpouseUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_SharedHouseholdDependents_PrimaryUserId_TaxYear_HouseholdId",
                table: "SharedHouseholdDependents",
                columns: new[] { "PrimaryUserId", "TaxYear", "HouseholdId" });

            migrationBuilder.CreateIndex(
                name: "IX_SharedHouseholdDependents_PrimaryUserId_TaxYear_PrimaryFamilyId",
                table: "SharedHouseholdDependents",
                columns: new[] { "PrimaryUserId", "TaxYear", "PrimaryFamilyId" });

            migrationBuilder.CreateIndex(
                name: "IX_SharedHouseholdDependents_SpouseUserId_TaxYear_SpouseFamilyId",
                table: "SharedHouseholdDependents",
                columns: new[] { "SpouseUserId", "TaxYear", "SpouseFamilyId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SharedHouseholdDependents");

            migrationBuilder.DropTable(
                name: "HouseholdMembers");
        }
    }
}
