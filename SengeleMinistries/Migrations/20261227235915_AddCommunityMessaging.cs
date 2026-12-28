using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddCommunityMessaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommunityConversations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MemberOneId = table.Column<int>(type: "int", nullable: false),
                    MemberTwoId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastMessageAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunityConversations", x => x.Id);
                    table.CheckConstraint("CK_CommunityConversation_MemberOrder", "[MemberOneId] < [MemberTwoId]");
                    table.ForeignKey(
                        name: "FK_CommunityConversations_CommunityProfiles_MemberOneId",
                        column: x => x.MemberOneId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                    table.ForeignKey(
                        name: "FK_CommunityConversations_CommunityProfiles_MemberTwoId",
                        column: x => x.MemberTwoId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                });

            migrationBuilder.CreateTable(
                name: "CommunityMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    SenderMemberId = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunityMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommunityMessages_CommunityConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "CommunityConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CommunityMessages_CommunityProfiles_SenderMemberId",
                        column: x => x.SenderMemberId,
                        principalTable: "CommunityProfiles",
                        principalColumn: "MemberId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityConversations_MemberOneId_LastMessageAtUtc",
                table: "CommunityConversations",
                columns: new[] { "MemberOneId", "LastMessageAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityConversations_MemberOneId_MemberTwoId",
                table: "CommunityConversations",
                columns: new[] { "MemberOneId", "MemberTwoId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommunityConversations_MemberTwoId_LastMessageAtUtc",
                table: "CommunityConversations",
                columns: new[] { "MemberTwoId", "LastMessageAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityMessages_ConversationId_CreatedAtUtc_Id",
                table: "CommunityMessages",
                columns: new[] { "ConversationId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityMessages_ConversationId_ReadAtUtc_SenderMemberId",
                table: "CommunityMessages",
                columns: new[] { "ConversationId", "ReadAtUtc", "SenderMemberId" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunityMessages_SenderMemberId",
                table: "CommunityMessages",
                column: "SenderMemberId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommunityMessages");

            migrationBuilder.DropTable(
                name: "CommunityConversations");
        }
    }
}
