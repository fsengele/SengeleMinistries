using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddCommunityBlocks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommunityBlocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BlockerMemberId = table.Column<int>(type: "int", nullable: false),
                    BlockedMemberId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunityBlocks", x => x.Id);
                    table.CheckConstraint("CK_CommunityBlock_DifferentMembers", "[BlockerMemberId] <> [BlockedMemberId]");
                    table.ForeignKey(
                        name: "FK_CommunityBlocks_CommunityProfiles_BlockedMemberId",
                        column: x => x.BlockedMemberId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                    table.ForeignKey(
                        name: "FK_CommunityBlocks_CommunityProfiles_BlockerMemberId",
                        column: x => x.BlockerMemberId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityBlocks_BlockedMemberId",
                table: "CommunityBlocks",
                column: "BlockedMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_CommunityBlocks_BlockerMemberId_BlockedMemberId",
                table: "CommunityBlocks",
                columns: new[] { "BlockerMemberId", "BlockedMemberId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommunityBlocks");
        }
    }
}
