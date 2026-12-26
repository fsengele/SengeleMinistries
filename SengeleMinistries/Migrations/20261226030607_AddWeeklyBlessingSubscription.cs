using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SengeleMinistries.Migrations
{
    /// <inheritdoc />
    public partial class AddWeeklyBlessingSubscription : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "WeeklyBlessingLanguage",
                table: "Members",
                type: "nvarchar(5)",
                maxLength: 5,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WeeklyBlessingSubscribed",
                table: "Members",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "WeeklyBlessingSubscribedAtUtc",
                table: "Members",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WeeklyBlessingUnsubscribeTokenHash",
                table: "Members",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WeeklyBlessingLanguage",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "WeeklyBlessingSubscribed",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "WeeklyBlessingSubscribedAtUtc",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "WeeklyBlessingUnsubscribeTokenHash",
                table: "Members");
        }
    }
}
