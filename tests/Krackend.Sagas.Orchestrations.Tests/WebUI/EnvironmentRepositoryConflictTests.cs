using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Distribution;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Distribution.Repositories;
using Krackend.Sagas.Orchestrations.ControlPlane.Storage.EntityFramework.Infrastructure;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Distribution.Areas.OrchestratorDistribution.Pages.Environments;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Sieve.Services;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks repository uniqueness rejections after stale application lookups without claiming database race qualification.</summary>
public sealed class EnvironmentRepositoryConflictTests
{
    /// <summary>A real relational recheck rejects create or edit, retains the form and allows a corrected request.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StalePreflightRepositoryConflictRemainsAFieldFailure(bool editing)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ControlPlaneDbContext>().UseSqlite(connection).Options;
        await using var context = new ControlPlaneDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var repository = new DistributionEnvironmentRepository(context, Substitute.For<ISieveProcessor>());
        var occupied = Environment("Occupied", "qa");
        var editable = Environment("Original", "original");
        await repository.Create(occupied);
        await repository.Create(editable);
        var contract = Substitute.For<IDistributionEnvironmentRepository>();
        // Deliberately stale application lookup; the real repository must still recheck.
        contract.GetByCode(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((DistributionEnvironment)null!);
        contract.GetById(Arg.Any<Id>(), Arg.Any<CancellationToken>())
            .Returns(call => repository.GetById(call.Arg<Id>(), call.Arg<CancellationToken>()));
        contract.Create(Arg.Any<DistributionEnvironment>(), Arg.Any<CancellationToken>())
            .Returns(call => repository.Create(call.Arg<DistributionEnvironment>(), call.Arg<CancellationToken>()));
        contract.Update(Arg.Any<DistributionEnvironment>(), Arg.Any<CancellationToken>())
            .Returns(call => repository.Update(call.Arg<DistributionEnvironment>(), call.Arg<CancellationToken>()));
        var service = new DistributionEnvironmentApplicationService(contract);
        var model = Page(service, editing ? editable.Id.ToString() : "", "qa");
        model.ModelState.SetModelValue("Input.Code", "qa", "qa");
        model.ModelState.MarkFieldValid("Input.Code");

        var rejected = await model.OnPostUpsertAsync();

        Assert.IsType<PageResult>(rejected);
        Assert.Contains("already registered", Assert.Single(model.ModelState["Input.Code"]!.Errors).ErrorMessage);
        Assert.Equal("qa", model.ModelState["Input.Code"]!.AttemptedValue);
        Assert.Equal("Captured name", model.Input.Name);
        Assert.Equal("Captured description", model.Input.Description);
        Assert.False(model.Input.IsEnabled);
        Assert.Equal(2, await context.DistributionEnvironments.AsNoTracking().CountAsync());
        var unchanged = await repository.GetById(editable.Id);
        Assert.Equal("original", unchanged.Code);
        Assert.Equal("Original", unchanged.Name);
        Assert.Equal("Original description", unchanged.Description);
        var retry = Page(service, editing ? editable.Id.ToString() : "", "qa-new");

        Assert.IsType<RedirectToPageResult>(await retry.OnPostUpsertAsync());

        Assert.Equal(editing ? 2 : 3, await context.DistributionEnvironments.AsNoTracking().CountAsync());
        var saved = await repository.GetByCode("qa-new");
        Assert.Equal("Captured name", saved.Name);
        Assert.Equal("Captured description", saved.Description);
        if (editing) Assert.Equal(editable.Id, saved.Id);
    }

    /// <summary>Similar exception text never turns an unclassified persistence failure into field validation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnclassifiedWriteFailurePreservesItsOriginalException(bool databaseFailure)
    {
        var repository = Substitute.For<IDistributionEnvironmentRepository>();
        repository.GetByCode(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((DistributionEnvironment)null!);
        Exception failure = databaseFailure
            ? new DbUpdateException("Environment code 'qa' is already registered.")
            : new InvalidOperationException("Environment code 'qa' is already registered.");
        repository.Create(Arg.Any<DistributionEnvironment>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(failure));

        var observed = await Record.ExceptionAsync(() =>
            new DistributionEnvironmentApplicationService(repository).Upsert(new("", "Captured", "qa", "", true)));

        Assert.Same(failure, observed);
    }

    /// <summary>Cancellation during persistence propagates without a successful result or validation replacement.</summary>
    [Fact]
    public async Task PersistenceCancellationRemainsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var failure = new OperationCanceledException(cancellation.Token);
        var repository = Substitute.For<IDistributionEnvironmentRepository>();
        repository.GetByCode(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((DistributionEnvironment)null!);
        repository.Create(Arg.Any<DistributionEnvironment>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(failure));

        var observed = await Record.ExceptionAsync(() =>
            new DistributionEnvironmentApplicationService(repository).Upsert(new("", "Captured", "qa", "", true), cancellation.Token));

        Assert.Same(failure, observed);
    }

    private static DistributionEnvironment Environment(string name, string code)
        => new() { Id = Id.New(), Name = name, Code = code, Description = name + " description", IsEnabled = true, CreatedAtUtc = DateTime.UtcNow };

    private static IndexModel Page(IDistributionEnvironmentApplicationService service, string id, string code)
        => new(service)
        {
            Input = new() { EnvironmentId = id, Name = "Captured name", Code = code, Description = "Captured description", IsEnabled = false },
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() },
            TempData = new TempDataDictionary(new DefaultHttpContext(), Substitute.For<ITempDataProvider>())
        };
}
