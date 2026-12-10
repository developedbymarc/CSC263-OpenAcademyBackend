using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpenAcademy.Migrations
{
    /// <inheritdoc />
    public partial class AddLessonCompletionsAndModuleQuizzes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ModuleId",
                table: "Quizzes",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                INSERT INTO "Modules" ("Id", "CourseId", "Title", "Description", "Order", "Status", "CreatedAt", "UpdatedAt")
                SELECT gen_random_uuid(), q."CourseId", 'Imported quizzes', 'Module created to hold quizzes created before module association.', COALESCE(MAX(m."Order"), -1) + 1, 'Published', now(), now()
                FROM "Quizzes" q
                LEFT JOIN "Modules" m ON m."CourseId" = q."CourseId"
                GROUP BY q."CourseId"
                HAVING COUNT(m."Id") = 0;

                UPDATE "Quizzes" q
                SET "ModuleId" = (
                    SELECT m."Id"
                    FROM "Modules" m
                    WHERE m."CourseId" = q."CourseId"
                    ORDER BY m."Order" DESC, m."Id" DESC
                    LIMIT 1
                );
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "ModuleId",
                table: "Quizzes",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "LessonCompletions",
                columns: table => new
                {
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonCompletions", x => new { x.StudentId, x.LessonId });
                    table.ForeignKey(
                        name: "FK_LessonCompletions_Lessons_LessonId",
                        column: x => x.LessonId,
                        principalTable: "Lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LessonCompletions_StudentProfiles_StudentId",
                        column: x => x.StudentId,
                        principalTable: "StudentProfiles",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Quizzes_ModuleId",
                table: "Quizzes",
                column: "ModuleId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonCompletions_LessonId",
                table: "LessonCompletions",
                column: "LessonId");

            migrationBuilder.AddForeignKey(
                name: "FK_Quizzes_Modules_ModuleId",
                table: "Quizzes",
                column: "ModuleId",
                principalTable: "Modules",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Quizzes_Modules_ModuleId",
                table: "Quizzes");

            migrationBuilder.DropTable(
                name: "LessonCompletions");

            migrationBuilder.DropIndex(
                name: "IX_Quizzes_ModuleId",
                table: "Quizzes");

            migrationBuilder.DropColumn(
                name: "ModuleId",
                table: "Quizzes");
        }
    }
}
