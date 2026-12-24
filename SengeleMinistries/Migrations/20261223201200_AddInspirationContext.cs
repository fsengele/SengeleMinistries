using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddInspirationContext : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Context",
                table: "InspirationMessages",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "General");

            migrationBuilder.CreateIndex(
                name: "IX_InspirationMessages_Language_Context_IsPublished_IsApproved_PublishedAt",
                table: "InspirationMessages",
                columns: new[] { "Language", "Context", "IsPublished", "IsApproved", "PublishedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InspirationMessages_Language_Context_IsPublished_IsApproved_PublishedAt",
                table: "InspirationMessages");

            migrationBuilder.DropColumn(
                name: "Context",
                table: "InspirationMessages");
        }
    }
}
