using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Orchestrator.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialOrchSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "orch");

            migrationBuilder.CreateTable(
                name: "ConfigVersions",
                schema: "orch",
                columns: table => new
                {
                    Version = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChangedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    DiffSummary = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConfigVersions", x => x.Version);
                });

            migrationBuilder.CreateTable(
                name: "Turns",
                schema: "orch",
                columns: table => new
                {
                    TurnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    EmployeeRoles = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    MessageMasked = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Answer = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Outcome = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                    IsConfirmation = table.Column<bool>(type: "bit", nullable: false),
                    Hops = table.Column<int>(type: "int", nullable: false),
                    LatencyMs = table.Column<int>(type: "int", nullable: true),
                    PromptTokens = table.Column<int>(type: "int", nullable: true),
                    CompletionTokens = table.Column<int>(type: "int", nullable: true),
                    RouterModel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ConfigVersion = table.Column<int>(type: "int", nullable: false),
                    PromptVersion = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Turns", x => x.TurnId);
                });

            migrationBuilder.CreateTable(
                name: "Feedback",
                schema: "orch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TurnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Rating = table.Column<short>(type: "smallint", nullable: true),
                    Comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CorrectedAnswer = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Feedback", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Feedback_Turns_TurnId",
                        column: x => x.TurnId,
                        principalSchema: "orch",
                        principalTable: "Turns",
                        principalColumn: "TurnId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ToolCalls",
                schema: "orch",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TurnId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Seq = table.Column<int>(type: "int", nullable: false),
                    AgentName = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    RequestText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ConfirmedActionId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                    ActionId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    LatencyMs = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ToolCalls", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ToolCalls_Turns_TurnId",
                        column: x => x.TurnId,
                        principalSchema: "orch",
                        principalTable: "Turns",
                        principalColumn: "TurnId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConfigVersions_File",
                schema: "orch",
                table: "ConfigVersions",
                columns: new[] { "FileName", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Feedback_TurnId",
                schema: "orch",
                table: "Feedback",
                column: "TurnId");

            migrationBuilder.CreateIndex(
                name: "IX_ToolCalls_Agent",
                schema: "orch",
                table: "ToolCalls",
                columns: new[] { "AgentName", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ToolCalls_Turn",
                schema: "orch",
                table: "ToolCalls",
                columns: new[] { "TurnId", "Seq" });

            migrationBuilder.CreateIndex(
                name: "IX_Turns_Employee",
                schema: "orch",
                table: "Turns",
                columns: new[] { "EmployeeKey", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Turns_Outcome",
                schema: "orch",
                table: "Turns",
                columns: new[] { "Outcome", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Turns_Session",
                schema: "orch",
                table: "Turns",
                columns: new[] { "SessionId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConfigVersions",
                schema: "orch");

            migrationBuilder.DropTable(
                name: "Feedback",
                schema: "orch");

            migrationBuilder.DropTable(
                name: "ToolCalls",
                schema: "orch");

            migrationBuilder.DropTable(
                name: "Turns",
                schema: "orch");
        }
    }
}
