using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Krackend.Sagas.Orchestrations.RuntimeHost.Sample.Migrations.RuntimeStorage
{
    /// <inheritdoc />
    public partial class AddRuntimeDeploymentActors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AppliedBy",
                schema: "Runtime",
                table: "RuntimeArtifactDeploymentHistory",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PromotedBy",
                schema: "Runtime",
                table: "RuntimeArtifactDeploymentHistory",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AppliedBy",
                schema: "Runtime",
                table: "RuntimeArtifactDeploymentHistory");

            migrationBuilder.DropColumn(
                name: "PromotedBy",
                schema: "Runtime",
                table: "RuntimeArtifactDeploymentHistory");
        }
    }
}
