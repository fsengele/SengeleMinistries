using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddCommunityReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommunityReports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReporterMemberId = table.Column<int>(type: "int", nullable: false),
                    ReportedMemberId = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedByMemberId = table.Column<int>(type: "int", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AdminNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunityReports", x => x.Id);
                    table.CheckConstraint("CK_CommunityReport_DifferentMembers", "[ReporterMemberId] <> [ReportedMemberId]");
                    table.CheckConstraint("CK_CommunityReport_Status", "[Status] IN ('Pending', 'UnderReview', 'Resolved', 'Dismissed')");
                    table.ForeignKey(
                        name: "FK_CommunityReports_CommunityProfiles_ReportedMemberId",
                        column: x => x.ReportedMemberId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                    table.ForeignKey(
                        name: "FK_CommunityReports_CommunityProfiles_ReporterMemberId",
                        column: x => x.ReporterMemberId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                    table.ForeignKey(
                        name: "FK_CommunityReports_Members_ReviewedByMemberId",
                        column: x => x.ReviewedByMemberId,
                        principalTable: "Members",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityReports_ReportedMemberId_Status",
                table: "CommunityReports",
                columns: new[] { "ReportedMemberId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityReports_ReporterMemberId_ReportedMemberId_CreatedAtUtc",
                table: "CommunityReports",
                columns: new[] { "ReporterMemberId", "ReportedMemberId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityReports_ReviewedByMemberId",
                table: "CommunityReports",
                column: "ReviewedByMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_CommunityReports_Status_CreatedAtUtc",
                table: "CommunityReports",
                columns: new[] { "Status", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommunityReports");
        }
    }
}
