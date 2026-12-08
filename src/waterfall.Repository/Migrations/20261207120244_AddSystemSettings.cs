using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace waterfall.Repository.Migrations
{
    /// <inheritdoc />
    public partial class AddSystemSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            if (migrationBuilder.IsSqlServer())
            {
                migrationBuilder.CreateTable(
                    name: "SystemSettings",
                    columns: table => new
                    {
                        Id = table.Column<int>(type: "int", nullable: false),
                        BackgroundParsingEnabled = table.Column<bool>(type: "bit", nullable: false),
                        Interval = table.Column<long>(type: "bigint", nullable: false),
                        DouPages = table.Column<int>(type: "int", nullable: false),
                        WorkUaPages = table.Column<int>(type: "int", nullable: false),
                        RobotaUaPages = table.Column<int>(type: "int", nullable: false),
                        DjinniPages = table.Column<int>(type: "int", nullable: false),
                        RequestDelay = table.Column<long>(type: "bigint", nullable: false),
                        ModifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                        ModifiedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                    },
                    constraints: table =>
                    {
                        table.PrimaryKey("PK_SystemSettings", x => x.Id);
                    });
            }
            else
            {
                migrationBuilder.CreateTable(
                    name: "SystemSettings",
                    columns: table => new
                    {
                        Id = table.Column<int>(type: "INTEGER", nullable: false),
                        BackgroundParsingEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                        Interval = table.Column<long>(type: "INTEGER", nullable: false),
                        DouPages = table.Column<int>(type: "INTEGER", nullable: false),
                        WorkUaPages = table.Column<int>(type: "INTEGER", nullable: false),
                        RobotaUaPages = table.Column<int>(type: "INTEGER", nullable: false),
                        DjinniPages = table.Column<int>(type: "INTEGER", nullable: false),
                        RequestDelay = table.Column<long>(type: "INTEGER", nullable: false),
                        ModifiedAt = table.Column<long>(type: "INTEGER", nullable: false),
                        ModifiedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true)
                    },
                    constraints: table =>
                    {
                        table.PrimaryKey("PK_SystemSettings", x => x.Id);
                    });
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SystemSettings");
        }
    }
}
