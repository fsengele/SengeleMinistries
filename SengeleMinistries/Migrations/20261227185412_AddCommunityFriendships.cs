using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddCommunityFriendships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommunityFriendships",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MemberOneId = table.Column<int>(type: "int", nullable: false),
                    MemberTwoId = table.Column<int>(type: "int", nullable: false),
                    RequestedByMemberId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RespondedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunityFriendships", x => x.Id);
                    table.CheckConstraint("CK_CommunityFriendship_MemberOrder", "[MemberOneId] < [MemberTwoId]");
                    table.CheckConstraint("CK_CommunityFriendship_Requester", "[RequestedByMemberId] = [MemberOneId] OR [RequestedByMemberId] = [MemberTwoId]");
                    table.CheckConstraint("CK_CommunityFriendship_Status", "[Status] IN ('Pending', 'Accepted', 'Declined')");
                    table.ForeignKey(
                        name: "FK_CommunityFriendships_CommunityProfiles_MemberOneId",
                        column: x => x.MemberOneId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                    table.ForeignKey(
                        name: "FK_CommunityFriendships_CommunityProfiles_MemberTwoId",
                        column: x => x.MemberTwoId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityFriendships_MemberOneId_MemberTwoId",
                table: "CommunityFriendships",
                columns: new[] { "MemberOneId", "MemberTwoId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommunityFriendships_MemberOneId_Status",
                table: "CommunityFriendships",
                columns: new[] { "MemberOneId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityFriendships_MemberTwoId_Status",
                table: "CommunityFriendships",
                columns: new[] { "MemberTwoId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommunityFriendships");
        }
    }
}
