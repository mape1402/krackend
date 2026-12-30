using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Krackend.Sagas.Orchestrations.ControlPlaneHost.Sample.Migrations.ControlPlaneStorage;

/// <summary>Adds an optional trigger-path graph to the sample SQL Server design store.</summary>
[DbContext(typeof(ControlPlaneDbContext))]
[Migration("20261230000000_AddTriggerPathGraph")]
public sealed class AddTriggerPathGraph : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "TriggerPathGraphJson", schema: "Design", table: "OrchestrationVersions", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "NormalizationGatesJson", schema: "Design", table: "OrchestrationVersions", type: "nvarchar(max)", nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "TriggerPathGraphJson", schema: "Design", table: "OrchestrationVersions");
        migrationBuilder.DropColumn(name: "NormalizationGatesJson", schema: "Design", table: "OrchestrationVersions");
    }
}
