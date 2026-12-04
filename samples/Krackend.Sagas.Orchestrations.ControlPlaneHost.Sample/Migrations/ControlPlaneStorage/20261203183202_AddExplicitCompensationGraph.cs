using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Krackend.Sagas.Orchestrations.ControlPlaneHost.Sample.Migrations.ControlPlaneStorage
{
    /// <inheritdoc />
    public partial class AddExplicitCompensationGraph : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompensationPlans",
                schema: "Design",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    OrchestrationVersionId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationPlans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationPlans_OrchestrationVersions_OrchestrationVersionId",
                        column: x => x.OrchestrationVersionId,
                        principalSchema: "Design",
                        principalTable: "OrchestrationVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CompensationStageDefinitions",
                schema: "Design",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompensationPlanId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    Order = table.Column<int>(type: "int", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    ExecutionConditionJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationStageDefinitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationStageDefinitions_CompensationPlans_CompensationPlanId",
                        column: x => x.CompensationPlanId,
                        principalSchema: "Design",
                        principalTable: "CompensationPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CompensationBranchRules",
                schema: "Design",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompensationStageDefinitionId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    FromType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FromId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ConditionJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NavigateToType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    NavigateToId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationBranchRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationBranchRules_CompensationStageDefinitions_CompensationStageDefinitionId",
                        column: x => x.CompensationStageDefinitionId,
                        principalSchema: "Design",
                        principalTable: "CompensationStageDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CompensationParallelGroups",
                schema: "Design",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompensationStageDefinitionId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    JoinPolicy = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    MaxParallelAgents = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationParallelGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationParallelGroups_CompensationStageDefinitions_CompensationStageDefinitionId",
                        column: x => x.CompensationStageDefinitionId,
                        principalSchema: "Design",
                        principalTable: "CompensationStageDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CompensationTaskDefinitions",
                schema: "Design",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompensationStageDefinitionId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExecutionMode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ParallelGroupId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    ExecutionConditionJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TransformationJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ConfigurationJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RetryPolicyJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TimeoutPolicyJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OnErrorPolicy = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DispatchType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationTaskDefinitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationTaskDefinitions_CompensationParallelGroups_ParallelGroupId",
                        column: x => x.ParallelGroupId,
                        principalSchema: "Design",
                        principalTable: "CompensationParallelGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompensationTaskDefinitions_CompensationStageDefinitions_CompensationStageDefinitionId",
                        column: x => x.CompensationStageDefinitionId,
                        principalSchema: "Design",
                        principalTable: "CompensationStageDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CompensationRelations",
                schema: "Design",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompensationPlanId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ForwardElementType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ForwardElementId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompensationTaskId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ActivationPolicy = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompensationRelations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CompensationRelations_CompensationPlans_CompensationPlanId",
                        column: x => x.CompensationPlanId,
                        principalSchema: "Design",
                        principalTable: "CompensationPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CompensationRelations_CompensationTaskDefinitions_CompensationTaskId",
                        column: x => x.CompensationTaskId,
                        principalSchema: "Design",
                        principalTable: "CompensationTaskDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompensationBranchRules_CompensationStageDefinitionId",
                schema: "Design",
                table: "CompensationBranchRules",
                column: "CompensationStageDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationParallelGroups_CompensationStageDefinitionId",
                schema: "Design",
                table: "CompensationParallelGroups",
                column: "CompensationStageDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationPlans_OrchestrationVersionId",
                schema: "Design",
                table: "CompensationPlans",
                column: "OrchestrationVersionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompensationRelations_CompensationPlanId_ForwardElementType_ForwardElementId",
                schema: "Design",
                table: "CompensationRelations",
                columns: new[] { "CompensationPlanId", "ForwardElementType", "ForwardElementId" });

            migrationBuilder.CreateIndex(
                name: "IX_CompensationRelations_CompensationPlanId_ForwardElementType_ForwardElementId_CompensationTaskId",
                schema: "Design",
                table: "CompensationRelations",
                columns: new[] { "CompensationPlanId", "ForwardElementType", "ForwardElementId", "CompensationTaskId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompensationRelations_CompensationTaskId",
                schema: "Design",
                table: "CompensationRelations",
                column: "CompensationTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationStageDefinitions_CompensationPlanId_Key",
                schema: "Design",
                table: "CompensationStageDefinitions",
                columns: new[] { "CompensationPlanId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompensationStageDefinitions_CompensationPlanId_Order",
                schema: "Design",
                table: "CompensationStageDefinitions",
                columns: new[] { "CompensationPlanId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_CompensationTaskDefinitions_CompensationStageDefinitionId_Key",
                schema: "Design",
                table: "CompensationTaskDefinitions",
                columns: new[] { "CompensationStageDefinitionId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompensationTaskDefinitions_CompensationStageDefinitionId_Order",
                schema: "Design",
                table: "CompensationTaskDefinitions",
                columns: new[] { "CompensationStageDefinitionId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_CompensationTaskDefinitions_ParallelGroupId",
                schema: "Design",
                table: "CompensationTaskDefinitions",
                column: "ParallelGroupId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompensationBranchRules",
                schema: "Design");

            migrationBuilder.DropTable(
                name: "CompensationRelations",
                schema: "Design");

            migrationBuilder.DropTable(
                name: "CompensationTaskDefinitions",
                schema: "Design");

            migrationBuilder.DropTable(
                name: "CompensationParallelGroups",
                schema: "Design");

            migrationBuilder.DropTable(
                name: "CompensationStageDefinitions",
                schema: "Design");

            migrationBuilder.DropTable(
                name: "CompensationPlans",
                schema: "Design");
        }
    }
}
