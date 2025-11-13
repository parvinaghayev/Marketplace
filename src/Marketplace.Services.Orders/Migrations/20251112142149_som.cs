using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Marketplace.Services.Orders.Migrations
{
    /// <inheritdoc />
    public partial class som : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CorrelationId",
                table: "Outbox",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CorrelationId",
                table: "Inbox",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CorrelationId",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "CorrelationId",
                table: "Inbox");
        }
    }
}
