using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace waterfall.Repository.Migrations
{
    /// <inheritdoc />
    public partial class CreateUserSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            if (migrationBuilder.IsSqlServer())
            {
                migrationBuilder.CreateTable(
                    name: "UserSessions",
                    columns: table => new
                    {
                        Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                        UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                        RefreshTokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                        CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                        ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                        RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                        ReplacedBySessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                    },
                    constraints: table =>
                    {
                        table.PrimaryKey("PK_UserSessions", x => x.Id);
                        table.ForeignKey(
                            name: "FK_UserSessions_Users_UserId",
                            column: x => x.UserId,
                            principalTable: "Users",
                            principalColumn: "Id",
                            onDelete: ReferentialAction.Cascade);
                    });
            }
            else
            {
                // SQLite зберігає DateTimeOffset як long (див. WaterfallDbContext).
                migrationBuilder.CreateTable(
                    name: "UserSessions",
                    columns: table => new
                    {
                        Id = table.Column<Guid>(type: "TEXT", nullable: false),
                        UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                        RefreshTokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                        CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                        ExpiresAt = table.Column<long>(type: "INTEGER", nullable: false),
                        RevokedAt = table.Column<long>(type: "INTEGER", nullable: true),
                        ReplacedBySessionId = table.Column<Guid>(type: "TEXT", nullable: true)
                    },
                    constraints: table =>
                    {
                        table.PrimaryKey("PK_UserSessions", x => x.Id);
                        table.ForeignKey(
                            name: "FK_UserSessions_Users_UserId",
                            column: x => x.UserId,
                            principalTable: "Users",
                            principalColumn: "Id",
                            onDelete: ReferentialAction.Cascade);
                    });
            }

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_RefreshTokenHash",
                table: "UserSessions",
                column: "RefreshTokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserSessions_UserId",
                table: "UserSessions",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "UserSessions");
        }
    }
}
