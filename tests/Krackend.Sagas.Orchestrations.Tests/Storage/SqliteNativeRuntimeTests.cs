using Microsoft.Data.Sqlite;

namespace Krackend.Sagas.Orchestrations.Tests.Storage;

public sealed class SqliteNativeRuntimeTests
{
    [Fact]
    public void LoadedNativeEngineMeetsPatchedMinimum()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sqlite_version()";

        var actual = Version.Parse(Assert.IsType<string>(command.ExecuteScalar()));
        var minimum = new Version(3, 50, 2);
        Assert.True(actual >= minimum,
            $"Loaded SQLite {actual} must meet the patched minimum {minimum}.");
    }
}
