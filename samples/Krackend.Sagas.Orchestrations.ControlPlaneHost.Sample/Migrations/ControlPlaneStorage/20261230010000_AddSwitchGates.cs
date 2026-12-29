using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace Krackend.Sagas.Orchestrations.ControlPlaneHost.Sample.Migrations.ControlPlaneStorage;

/// <summary>Adds optional switch definitions to the sample SQL Server design store.</summary>
[DbContext(typeof(ControlPlaneDbContext))]
[Migration("20261230010000_AddSwitchGates")]
public sealed class AddSwitchGates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "SwitchGatesJson", schema: "Design", table: "OrchestrationVersions", type: "nvarchar(max)", nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "SwitchGatesJson", schema: "Design", table: "OrchestrationVersions");
}
