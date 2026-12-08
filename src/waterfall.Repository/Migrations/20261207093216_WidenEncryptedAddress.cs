using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace waterfall.Repository.Migrations
{
    /// <inheritdoc />
    public partial class WidenEncryptedAddress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQLite зберігає TEXT без обмеження довжини — зміна потрібна лише для SQL Server.
            if (migrationBuilder.IsSqlServer())
            {
                migrationBuilder.AlterColumn<string>(
                    name: "Address",
                    table: "UserPersonalData",
                    type: "nvarchar(512)",
                    maxLength: 512,
                    nullable: true,
                    oldClrType: typeof(string),
                    oldType: "nvarchar(300)",
                    oldMaxLength: 300,
                    oldNullable: true);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            if (migrationBuilder.IsSqlServer())
            {
                migrationBuilder.AlterColumn<string>(
                    name: "Address",
                    table: "UserPersonalData",
                    type: "nvarchar(300)",
                    maxLength: 300,
                    nullable: true,
                    oldClrType: typeof(string),
                    oldType: "nvarchar(512)",
                    oldMaxLength: 512,
                    oldNullable: true);
            }
        }
    }
}
