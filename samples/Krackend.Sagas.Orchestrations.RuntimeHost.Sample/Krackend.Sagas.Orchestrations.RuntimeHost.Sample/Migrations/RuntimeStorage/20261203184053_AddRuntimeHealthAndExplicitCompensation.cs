using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Krackend.Sagas.Orchestrations.RuntimeHost.Sample.Migrations.RuntimeStorage
{
    /// <inheritdoc />
    public partial class AddRuntimeHealthAndExplicitCompensation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CompensationExecutions_Instance_SourceTask_CompensationTask",
                schema: "Runtime",
                table: "CompensationExecutions");

            migrationBuilder.AlterColumn<byte[]>(
                name: "SourceTaskExecutionId",
                schema: "Runtime",
                table: "CompensationExecutions",
                type: "binary(16)",
                nullable: true,
                oldClrType: typeof(byte[]),
                oldType: "binary(16)");

            migrationBuilder.AddColumn<byte[]>(
                name: "CompensationPlanExecutionId",
                schema: "Runtime",
                table: "CompensationExecutions",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CompensationTaskDefinitionId",
                schema: "Runtime",
                table: "CompensationExecutions",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CompensationPlanExecutions",
                schema: "Runtime",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    OrchestrationInstanceId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    RuntimeArtifactId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompensationPlanId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    StartedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastUpdatedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationPlanExecutions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationPlanExecutions_OrchestrationInstances_OrchestrationInstanceId",
                        column: x => x.OrchestrationInstanceId,
                        principalSchema: "Runtime",
                        principalTable: "OrchestrationInstances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RuntimeHealthHistory",
                schema: "Runtime",
                columns: table => new
                {
                    ReplicaId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ReplicaBootId = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    ObservedOnUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SignalsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TriggerMessages = table.Column<long>(type: "bigint", nullable: false),
                    BackchannelMessages = table.Column<long>(type: "bigint", nullable: false),
                    EventsPublished = table.Column<long>(type: "bigint", nullable: false),
                    TasksDispatched = table.Column<long>(type: "bigint", nullable: false),
                    TaskRetries = table.Column<long>(type: "bigint", nullable: false),
                    TasksProcessed = table.Column<long>(type: "bigint", nullable: false),
                    TasksFailed = table.Column<long>(type: "bigint", nullable: false),
                    CpuPercent = table.Column<double>(type: "float", nullable: true),
                    WorkingSetBytes = table.Column<long>(type: "bigint", nullable: true),
                    PrivateMemoryBytes = table.Column<long>(type: "bigint", nullable: true),
                    ManagedHeapBytes = table.Column<long>(type: "bigint", nullable: true),
                    MemoryCeilingBytes = table.Column<long>(type: "bigint", nullable: true),
                    AvailableWorkers = table.Column<int>(type: "int", nullable: true),
                    MaximumWorkers = table.Column<int>(type: "int", nullable: true),
                    AvailableIo = table.Column<int>(type: "int", nullable: true),
                    MaximumIo = table.Column<int>(type: "int", nullable: true),
                    PendingWorkItems = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RuntimeHealthHistory", x => new { x.ReplicaId, x.ReplicaBootId, x.ObservedOnUtc });
                });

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
                name: "IX_CompensationExecutions_Instance_SourceTask_CompensationTask",
                schema: "Runtime",
                table: "CompensationExecutions",
                columns: new[] { "OrchestrationInstanceId", "SourceTaskExecutionId", "CompensationTaskKey" },
                unique: true,
                filter: "[SourceTaskExecutionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationExecutions_PlanExecution_TaskDefinition",
                schema: "Runtime",
                table: "CompensationExecutions",
                columns: new[] { "CompensationPlanExecutionId", "CompensationTaskDefinitionId" },
                unique: true,
                filter: "[CompensationPlanExecutionId] IS NOT NULL AND [CompensationTaskDefinitionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationPlanExecutions_OrchestrationInstanceId",
                schema: "Runtime",
                table: "CompensationPlanExecutions",
                column: "OrchestrationInstanceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RuntimeHealthHistory_ObservedOnUtc",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                column: "ObservedOnUtc");

            migrationBuilder.CreateIndex(
                name: "IX_RuntimeHealthHistory_ReplicaId_ObservedOnUtc",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                columns: new[] { "ReplicaId", "ObservedOnUtc" });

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

            migrationBuilder.AddForeignKey(
                name: "FK_CompensationExecutions_CompensationPlanExecutions_CompensationPlanExecutionId",
                schema: "Runtime",
                table: "CompensationExecutions",
                column: "CompensationPlanExecutionId",
                principalSchema: "Runtime",
                principalTable: "CompensationPlanExecutions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CompensationExecutions_CompensationPlanExecutions_CompensationPlanExecutionId",
                schema: "Runtime",
                table: "CompensationExecutions");

            migrationBuilder.DropTable(
                name: "CompensationPlanExecutions",
                schema: "Runtime");

            migrationBuilder.DropTable(
                name: "RuntimeHealthHistory",
                schema: "Runtime");

            migrationBuilder.DropTable(
                name: "RuntimeLogIncidents",
                schema: "Runtime");

            migrationBuilder.DropIndex(
                name: "IX_CompensationExecutions_Instance_SourceTask_CompensationTask",
                schema: "Runtime",
                table: "CompensationExecutions");

            migrationBuilder.DropIndex(
                name: "IX_CompensationExecutions_PlanExecution_TaskDefinition",
                schema: "Runtime",
                table: "CompensationExecutions");

            migrationBuilder.DropColumn(
                name: "CompensationPlanExecutionId",
                schema: "Runtime",
                table: "CompensationExecutions");

            migrationBuilder.DropColumn(
                name: "CompensationTaskDefinitionId",
                schema: "Runtime",
                table: "CompensationExecutions");

            migrationBuilder.AlterColumn<byte[]>(
                name: "SourceTaskExecutionId",
                schema: "Runtime",
                table: "CompensationExecutions",
                type: "binary(16)",
                nullable: false,
                defaultValue: new byte[0],
                oldClrType: typeof(byte[]),
                oldType: "binary(16)",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompensationExecutions_Instance_SourceTask_CompensationTask",
                schema: "Runtime",
                table: "CompensationExecutions",
                columns: new[] { "OrchestrationInstanceId", "SourceTaskExecutionId", "CompensationTaskKey" },
                unique: true);
        }
    }
}
