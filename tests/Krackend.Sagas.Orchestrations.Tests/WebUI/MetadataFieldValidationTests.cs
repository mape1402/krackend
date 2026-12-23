using FluentValidation;
using System.Text.Json;
using global::ButterMorph.Abstractions;
using global::ButterMorph.SchemaDesign;
using global::ButterMorph.Web.Razor;
using Krackend.Sagas.Orchestrations.Abstractions.Primitives;
using Krackend.Sagas.Orchestrations.ControlPlane.Application.Design;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Core;
using Krackend.Sagas.Orchestrations.ControlPlane.Design.Storage;
using Krackend.Sagas.Orchestrations.ControlPlane.WebUI.Design.ButterMorph;
using NSubstitute;

namespace Krackend.Sagas.Orchestrations.Tests.WebUI;

/// <summary>Checks typed metadata failures through the real handler and schema-designer adapter.</summary>
public sealed class MetadataFieldValidationTests
{
    /// <summary>Duplicate descriptor and source keys retain capture and return field diagnostics before a corrected save.</summary>
    [Theory]
    [InlineData(false, "Key", "DuplicateKey")]
    [InlineData(true, "Metadata.sourceKey", "DuplicateSourceKey")]
    public async Task DuplicateReturnsFieldDiagnosticAndAllowsRetry(bool sourceDuplicate, string path, string code)
    {
        var repository = Substitute.For<IMetadataDescriptorRepository>();
        var existing = new MetadataDescriptor
        {
            Id = Id.New(), Key = "Captured_Metadata", SourceKey = "occupied-source", DisplayName = "Existing",
            SchemaJson = "{}", ContentHash = "synthetic-existing"
        };
        if (!sourceDuplicate)
            repository.GetByKey("Captured_Metadata", Arg.Any<CancellationToken>()).Returns(existing);
        repository.GetAllDescriptors(Arg.Any<CancellationToken>()).Returns([existing]);
        var service = CreateService(repository);
        var host = CreateHost(repository, service);
        var definition = Definition("Captured_Metadata", sourceDuplicate ? " OCCUPIED-SOURCE " : "free-source");
        var sourceKey = definition.Metadata["sourceKey"].GetString();
        var request = new ButterMorphPayloadSchemaDesignerSaveRequest { ContextKey = "metadata:new", Definition = definition };

        var rejected = await host.Save(request);

        Assert.False(rejected.Succeeded);
        var error = Assert.Single(rejected.Diagnostics);
        Assert.Equal(path, error.Path);
        Assert.Equal(code, error.Code);
        Assert.Equal("Error", error.Severity);
        Assert.Equal("Captured_Metadata", definition.Key);
        Assert.Equal("Retain metadata name", definition.Name);
        Assert.Equal("Retain metadata description", definition.Description);
        Assert.Equal(sourceKey, definition.Metadata["sourceKey"].GetString());
        await repository.DidNotReceiveWithAnyArgs().Upsert(default!, default);

        definition.Key = "New_Metadata";
        definition.Metadata = new Dictionary<string, JsonElement> { ["sourceKey"] = JsonSerializer.SerializeToElement("new-source") };
        Assert.True((await host.Save(request)).Succeeded);
        await repository.Received(1).Upsert(Arg.Is<MetadataDescriptor>(value => value.Key == "New_Metadata" && value.SourceKey == "new-source"), Arg.Any<CancellationToken>());
    }

    /// <summary>Required and malformed metadata keys are identified without invoking the application write.</summary>
    [Theory]
    [InlineData("", "Required")]
    [InlineData("bad key", "InvalidFormat")]
    public async Task InvalidKeyReturnsFieldDiagnosticWithoutWrite(string key, string code)
    {
        var service = Substitute.For<IMetadataDescriptorApplicationService>();
        var definition = Definition(key, "source");

        var result = await CreateHost(Substitute.For<IMetadataDescriptorRepository>(), service).Save(
            new ButterMorphPayloadSchemaDesignerSaveRequest { ContextKey = "metadata:new", Definition = definition });

        Assert.False(result.Succeeded);
        Assert.Equal("Key", Assert.Single(result.Diagnostics).Path);
        Assert.Equal(code, Assert.Single(result.Diagnostics).Code);
        Assert.Equal(key, definition.Key);
        await service.DidNotReceiveWithAnyArgs().Upsert(default!, default);
    }

    /// <summary>The actual command validator's source-key error reaches the supported designer diagnostic field.</summary>
    [Fact]
    public async Task InvalidSourceKeyReturnsValidatorDiagnosticAndPreservesCapture()
    {
        var repository = Substitute.For<IMetadataDescriptorRepository>();
        var definition = Definition("Valid_Metadata", "bad\nsource");

        var result = await CreateHost(repository, CreateService(repository)).Save(
            new ButterMorphPayloadSchemaDesignerSaveRequest { ContextKey = "metadata:new", Definition = definition });

        Assert.False(result.Succeeded);
        Assert.Equal("Metadata.sourceKey", Assert.Single(result.Diagnostics).Path);
        Assert.Contains("control characters", result.Message);
        Assert.Equal("bad\nsource", definition.Metadata["sourceKey"].GetString());
        await repository.DidNotReceiveWithAnyArgs().Upsert(default!, default);
    }

    /// <summary>Unexpected technical failures are not relabeled as metadata field validation.</summary>
    [Fact]
    public async Task UnexpectedFailurePropagatesToNormalErrorHandling()
    {
        var error = new InvalidOperationException("Synthetic storage failure");
        var service = Substitute.For<IMetadataDescriptorApplicationService>();
        service.Upsert(Arg.Any<UpsertMetadataDescriptorCommand>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(error));
        var request = new ButterMorphPayloadSchemaDesignerSaveRequest
        {
            ContextKey = "metadata:new", Definition = Definition("Valid_Metadata", "source")
        };

        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateHost(Substitute.For<IMetadataDescriptorRepository>(), service).Save(request)));
    }

    private static IMetadataDescriptorApplicationService CreateService(IMetadataDescriptorRepository repository)
    {
        var handler = new UpsertMetadataDescriptorCommandHandler(repository);
        var validator = new UpsertMetadataDescriptorCommandValidator();
        var service = Substitute.For<IMetadataDescriptorApplicationService>();
        service.Upsert(Arg.Any<UpsertMetadataDescriptorCommand>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var command = call.Arg<UpsertMetadataDescriptorCommand>();
            var token = call.Arg<CancellationToken>();
            await validator.ValidateAndThrowAsync(command, token);
            return await handler.Handle(command, token);
        });
        return service;
    }

    private static MetadataDescriptorButterMorphSchemaDesignerHost CreateHost(
        IMetadataDescriptorRepository repository, IMetadataDescriptorApplicationService service)
        => new(repository, service, new PayloadSchemaDefinitionHydrator(), new PayloadSchemaBuilder());

    private static PayloadSchemaDefinition Definition(string key, string sourceKey)
        => new()
        {
            Key = key, Name = "Retain metadata name", Description = "Retain metadata description", Type = "object",
            Metadata = new Dictionary<string, JsonElement> { ["sourceKey"] = JsonSerializer.SerializeToElement(sourceKey) }
        };
}
