using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Krackend.Sagas.Orchestrations.ControlPlaneHost.Sample.Migrations.ControlPlaneStorage
{
    /// <inheritdoc />
    public partial class AddCompensationBackbonePlacement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ParallelGroupDefinitions_StageDefinitionId",
                schema: "Design",
                table: "ParallelGroupDefinitions");

            migrationBuilder.AddColumn<int>(
                name: "Order",
                schema: "Design",
                table: "ParallelGroupDefinitions",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "InsertBeforeForwardTaskId",
                schema: "Design",
                table: "CompensationTaskDefinitions",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "InsertBeforeForwardStageId",
                schema: "Design",
                table: "CompensationStageDefinitions",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ForwardParallelGroupId",
                schema: "Design",
                table: "CompensationParallelGroups",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "InsertBeforeForwardTaskId",
                schema: "Design",
                table: "CompensationParallelGroups",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Order",
                schema: "Design",
                table: "CompensationParallelGroups",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_ParallelGroupDefinitions_StageDefinitionId_Order",
                schema: "Design",
                table: "ParallelGroupDefinitions",
                columns: new[] { "StageDefinitionId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_CompensationParallelGroups_CompensationStageDefinitionId_ForwardParallelGroupId",
                schema: "Design",
                table: "CompensationParallelGroups",
                columns: new[] { "CompensationStageDefinitionId", "ForwardParallelGroupId" },
                unique: true,
                filter: "[ForwardParallelGroupId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationParallelGroups_CompensationStageDefinitionId_Order",
                schema: "Design",
                table: "CompensationParallelGroups",
                columns: new[] { "CompensationStageDefinitionId", "Order" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ParallelGroupDefinitions_StageDefinitionId_Order",
                schema: "Design",
                table: "ParallelGroupDefinitions");

            migrationBuilder.DropIndex(
                name: "IX_CompensationParallelGroups_CompensationStageDefinitionId_ForwardParallelGroupId",
                schema: "Design",
                table: "CompensationParallelGroups");

            migrationBuilder.DropIndex(
                name: "IX_CompensationParallelGroups_CompensationStageDefinitionId_Order",
                schema: "Design",
                table: "CompensationParallelGroups");

            migrationBuilder.DropColumn(
                name: "Order",
                schema: "Design",
                table: "ParallelGroupDefinitions");

            migrationBuilder.DropColumn(
                name: "InsertBeforeForwardTaskId",
                schema: "Design",
                table: "CompensationTaskDefinitions");

            migrationBuilder.DropColumn(
                name: "InsertBeforeForwardStageId",
                schema: "Design",
                table: "CompensationStageDefinitions");

            migrationBuilder.DropColumn(
                name: "ForwardParallelGroupId",
                schema: "Design",
                table: "CompensationParallelGroups");

            migrationBuilder.DropColumn(
                name: "InsertBeforeForwardTaskId",
                schema: "Design",
                table: "CompensationParallelGroups");

            migrationBuilder.DropColumn(
                name: "Order",
                schema: "Design",
                table: "CompensationParallelGroups");

            migrationBuilder.CreateIndex(
                name: "IX_ParallelGroupDefinitions_StageDefinitionId",
                schema: "Design",
                table: "ParallelGroupDefinitions",
                column: "StageDefinitionId");
        }
    }
}
