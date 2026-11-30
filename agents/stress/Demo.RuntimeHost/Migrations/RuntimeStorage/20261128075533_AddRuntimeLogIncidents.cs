using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Demo.RuntimeHost.Migrations.RuntimeStorage
{
    /// <inheritdoc />
    public partial class AddRuntimeLogIncidents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RuntimeLogIncidents",
                schema: "Runtime",
                columns: table => new
                {
                    ReplicaBootId = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    BucketOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ReplicaId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Category = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    EventId = table.Column<int>(type: "int", nullable: false),
                    EventName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    MessageTemplate = table.Column<string>(type: "nvarchar(max)", maxLength: 16384, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", maxLength: 16384, nullable: false),
                    ExceptionType = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    FirstSeenOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastSeenOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Occurrences = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RuntimeLogIncidents", x => new { x.ReplicaBootId, x.BucketOnUtc, x.Fingerprint });
                });

            migrationBuilder.CreateIndex(
                name: "IX_RuntimeLogIncidents_Fingerprint_ReplicaId_LastSeenOnUtc",
                schema: "Runtime",
                table: "RuntimeLogIncidents",
                columns: new[] { "Fingerprint", "ReplicaId", "LastSeenOnUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_RuntimeLogIncidents_LastSeenOnUtc",
                schema: "Runtime",
                table: "RuntimeLogIncidents",
                column: "LastSeenOnUtc");

            migrationBuilder.CreateIndex(
                name: "IX_RuntimeLogIncidents_Severity_LastSeenOnUtc",
                schema: "Runtime",
                table: "RuntimeLogIncidents",
                columns: new[] { "Severity", "LastSeenOnUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RuntimeLogIncidents",
                schema: "Runtime");
        }
    }
}
