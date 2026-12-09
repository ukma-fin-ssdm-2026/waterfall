using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace waterfall.Repository.Migrations
{
    /// <summary>
    /// Порядок карток у відповіді ШІ: складений ключ (MessageId, VacancyId) його не зберігає,
    /// а на «а що в другій?» консультант має знати, яка вакансія була другою.
    /// Старі зв'язки отримують 0 і читаються в порядку ключа.
    /// </summary>
    public partial class AddChatMessageVacancyPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Position",
                table: "ChatMessageVacancy",
                type: migrationBuilder.IsSqlServer() ? "int" : "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Position",
                table: "ChatMessageVacancy");
        }
    }
}
