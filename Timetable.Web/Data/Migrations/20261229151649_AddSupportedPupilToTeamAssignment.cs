using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Timetable.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportedPupilToTeamAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SupportedPupilId",
                table: "SessionTeamAssignments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SessionTeamAssignments_SupportedPupilId",
                table: "SessionTeamAssignments",
                column: "SupportedPupilId");

            migrationBuilder.AddForeignKey(
                name: "FK_SessionTeamAssignments_Pupils_SupportedPupilId",
                table: "SessionTeamAssignments",
                column: "SupportedPupilId",
                principalTable: "Pupils",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SessionTeamAssignments_Pupils_SupportedPupilId",
                table: "SessionTeamAssignments");

            migrationBuilder.DropIndex(
                name: "IX_SessionTeamAssignments_SupportedPupilId",
                table: "SessionTeamAssignments");

            migrationBuilder.DropColumn(
                name: "SupportedPupilId",
                table: "SessionTeamAssignments");
        }
    }
}
