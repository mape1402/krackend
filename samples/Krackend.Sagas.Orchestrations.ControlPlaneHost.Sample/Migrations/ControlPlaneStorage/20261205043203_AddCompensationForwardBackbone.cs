using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Krackend.Sagas.Orchestrations.ControlPlaneHost.Sample.Migrations.ControlPlaneStorage
{
    /// <inheritdoc />
    public partial class AddCompensationForwardBackbone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "ForwardStageId",
                schema: "Design",
                table: "CompensationStageDefinitions",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompensationStageDefinitions_CompensationPlanId_ForwardStageId",
                schema: "Design",
                table: "CompensationStageDefinitions",
                columns: new[] { "CompensationPlanId", "ForwardStageId" },
                unique: true,
                filter: "[ForwardStageId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CompensationStageDefinitions_CompensationPlanId_ForwardStageId",
                schema: "Design",
                table: "CompensationStageDefinitions");

            migrationBuilder.DropColumn(
                name: "ForwardStageId",
                schema: "Design",
                table: "CompensationStageDefinitions");
        }
    }
}
