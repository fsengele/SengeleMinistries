using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddAwinProductVariantGrouping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Audience",
                table: "Products",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalParentProductId",
                table: "Products",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Products_AffiliateProvider_AdvertiserId_Audience",
                table: "Products",
                columns: new[] { "AffiliateProvider", "AdvertiserId", "Audience" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_AffiliateProvider_AdvertiserId_ExternalParentProductId",
                table: "Products",
                columns: new[] { "AffiliateProvider", "AdvertiserId", "ExternalParentProductId" },
                filter: "[AffiliateProvider] IS NOT NULL AND [AdvertiserId] IS NOT NULL AND [ExternalParentProductId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Products_Audience",
                table: "Products",
                column: "Audience");

            migrationBuilder.CreateIndex(
                name: "IX_Products_IsPublished_Category_Audience",
                table: "Products",
                columns: new[] { "IsPublished", "Category", "Audience" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_AffiliateProvider_AdvertiserId_Audience",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_AffiliateProvider_AdvertiserId_ExternalParentProductId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_Audience",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_IsPublished_Category_Audience",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Audience",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ExternalParentProductId",
                table: "Products");
        }
    }
}
