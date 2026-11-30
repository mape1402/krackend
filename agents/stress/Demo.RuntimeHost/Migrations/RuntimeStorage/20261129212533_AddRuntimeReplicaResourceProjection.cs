using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Demo.RuntimeHost.Migrations.RuntimeStorage
{
    /// <inheritdoc />
    public partial class AddRuntimeReplicaResourceProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AvailableIo",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AvailableWorkers",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "CpuPercent",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ManagedHeapBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaximumIo",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaximumWorkers",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "MemoryCeilingBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PendingWorkItems",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PrivateMemoryBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "WorkingSetBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AvailableIo",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "AvailableWorkers",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "CpuPercent",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "ManagedHeapBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "MaximumIo",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "MaximumWorkers",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "MemoryCeilingBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "PendingWorkItems",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "PrivateMemoryBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory");

            migrationBuilder.DropColumn(
                name: "WorkingSetBytes",
                schema: "Runtime",
                table: "RuntimeHealthHistory");
        }
    }
}
