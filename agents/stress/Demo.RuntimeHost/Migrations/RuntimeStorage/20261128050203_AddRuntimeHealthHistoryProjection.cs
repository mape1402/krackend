using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Demo.RuntimeHost.Migrations.RuntimeStorage
{
    /// <inheritdoc />
    public partial class AddRuntimeHealthHistoryProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SagaStatisticsObservations_Pending_InstanceId_Revision",
                schema: "Runtime",
                table: "SagaStatisticsObservations");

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
                    TasksFailed = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RuntimeHealthHistory", x => new { x.ReplicaId, x.ReplicaBootId, x.ObservedOnUtc });
                });

            migrationBuilder.CreateIndex(
                name: "IX_SagaStatisticsObservations_InstanceId_Revision",
                schema: "Runtime",
                table: "SagaStatisticsObservations",
                columns: new[] { "InstanceId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SagaStatisticsObservations_Pending_InstanceId_Revision",
                schema: "Runtime",
                table: "SagaStatisticsObservations",
                columns: new[] { "InstanceId", "Revision" },
                filter: "[Processed] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OrchestrationInstances_Status_ExpiresOnUtc_Id",
                schema: "Runtime",
                table: "OrchestrationInstances",
                columns: new[] { "Status", "ExpiresOnUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_OrchestrationInstances_Status_IdleExpiresOnUtc_Id",
                schema: "Runtime",
                table: "OrchestrationInstances",
                columns: new[] { "Status", "IdleExpiresOnUtc", "Id" });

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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RuntimeHealthHistory",
                schema: "Runtime");

            migrationBuilder.DropIndex(
                name: "IX_SagaStatisticsObservations_InstanceId_Revision",
                schema: "Runtime",
                table: "SagaStatisticsObservations");

            migrationBuilder.DropIndex(
                name: "IX_SagaStatisticsObservations_Pending_InstanceId_Revision",
                schema: "Runtime",
                table: "SagaStatisticsObservations");

            migrationBuilder.DropIndex(
                name: "IX_OrchestrationInstances_Status_ExpiresOnUtc_Id",
                schema: "Runtime",
                table: "OrchestrationInstances");

            migrationBuilder.DropIndex(
                name: "IX_OrchestrationInstances_Status_IdleExpiresOnUtc_Id",
                schema: "Runtime",
                table: "OrchestrationInstances");

            migrationBuilder.CreateIndex(
                name: "IX_SagaStatisticsObservations_Pending_InstanceId_Revision",
                schema: "Runtime",
                table: "SagaStatisticsObservations",
                columns: new[] { "InstanceId", "Revision" },
                unique: true,
                filter: "[Processed] = 0");
        }
    }
}
