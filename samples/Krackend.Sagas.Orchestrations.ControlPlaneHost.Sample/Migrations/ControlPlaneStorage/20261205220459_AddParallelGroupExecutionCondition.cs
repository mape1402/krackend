using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Krackend.Sagas.Orchestrations.ControlPlaneHost.Sample.Migrations.ControlPlaneStorage
{
    /// <inheritdoc />
    public partial class AddParallelGroupExecutionCondition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExecutionConditionJson",
                schema: "Design",
                table: "ParallelGroupDefinitions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExecutionConditionJson",
                schema: "Design",
                table: "CompensationParallelGroups",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExecutionConditionJson",
                schema: "Design",
                table: "ParallelGroupDefinitions");

            migrationBuilder.DropColumn(
                name: "ExecutionConditionJson",
                schema: "Design",
                table: "CompensationParallelGroups");
        }
    }
}
