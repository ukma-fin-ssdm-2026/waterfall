using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace waterfall.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddLoginLockout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedLoginAttempts",
                table: "Users",
                type: migrationBuilder.IsSqlServer() ? "int" : "INTEGER",
                nullable: false,
                defaultValue: 0);

            // SQLite зберігає DateTimeOffset як long (див. WaterfallDbContext.OnModelCreating).
            if (migrationBuilder.IsSqlServer())
            {
                migrationBuilder.AddColumn<DateTimeOffset?>(
                    name: "LockedUntil",
                    table: "Users",
                    type: "datetimeoffset",
                    nullable: true);
            }
            else
            {
                migrationBuilder.AddColumn<long?>(
                    name: "LockedUntil",
                    table: "Users",
                    type: "INTEGER",
                    nullable: true);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailedLoginAttempts",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LockedUntil",
                table: "Users");
        }
    }
}
