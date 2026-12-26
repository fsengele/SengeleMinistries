using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddWeeklyBlessingDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WeeklyBlessingDeliveries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MemberId = table.Column<int>(type: "int", nullable: false),
                    InspirationMessageId = table.Column<int>(type: "int", nullable: false),
                    WeekStart = table.Column<DateTime>(type: "date", nullable: false),
                    Language = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SubscriptionStartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UnsubscribeTokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WeeklyBlessingDeliveries", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WeeklyBlessingDeliveries_MemberId_WeekStart",
                table: "WeeklyBlessingDeliveries",
                columns: new[] { "MemberId", "WeekStart" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WeeklyBlessingDeliveries_UnsubscribeTokenHash",
                table: "WeeklyBlessingDeliveries",
                column: "UnsubscribeTokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WeeklyBlessingDeliveries");
        }
    }
}
