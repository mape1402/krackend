using Krackend.Sagas.Orchestrations.Abstractions.Validation;

namespace Krackend.Sagas.Orchestrations.Tests.Design;

/// <summary>Verifies portable errors and explicit unresolved-reference warnings for library consumers.</summary>
public sealed class BindingReferenceContractTests
{
    private readonly IBindingReferenceValidator _validator = new BindingReferenceValidator();

    /// <summary>Rejects missing input even if a caller supplies a successful lookup status.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void EmptyReferencesAreErrors(string? value)
    {
        var diagnostic = Assert.Single(_validator.Validate(new("SchemaBinding.ContractKey", value!, BindingReferenceResolution.Found)));
        Assert.Equal("SchemaBinding.ContractKey", diagnostic.FieldPath);
        Assert.Equal("BindingRequired", diagnostic.Code);
        Assert.Equal(BindingDiagnosticSeverity.Error, diagnostic.Severity);
    }

    /// <summary>A lookup status cannot bypass malformed input checks.</summary>
    [Theory]
    [InlineData("Contract\nKey")]
    [InlineData("Contract\0Key")]
    [InlineData("Contract\u0085Key")]
    public void FoundReferencesStillRejectControlCharacters(string value)
    {
        var diagnostic = Assert.Single(_validator.Validate(new("SchemaBinding.ContractKey", value, BindingReferenceResolution.Found)));
        Assert.Equal("BindingControlCharacter", diagnostic.Code);
        Assert.Equal(BindingDiagnosticSeverity.Error, diagnostic.Severity);
    }

    /// <summary>Provider-owned grammar is preserved while unverified existence remains explicit.</summary>
    [Theory]
    [InlineData("Orders-QA.Events_v1")]
    [InlineData("tenant/orders/created")]
    [InlineData("orders.*.#")]
    [InlineData("external destination")]
    [InlineData("vendor-native@version")]
    public void UnverifiedReferencesRequireWarnings(string value)
    {
        var diagnostic = Assert.Single(_validator.Validate(new("Configuration.Topic", value)));
        Assert.Equal("Configuration.Topic", diagnostic.FieldPath);
        Assert.Equal("BindingUnverified", diagnostic.Code);
        Assert.Equal(BindingDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("before activating", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Only an actual successful lookup removes the unresolved-reference warning.</summary>
    [Fact]
    public void VerifiedReferencesHaveNoDiagnostics()
        => Assert.Empty(_validator.Validate(new("SchemaBinding.ContractKey", "Orders.Created", BindingReferenceResolution.Found)));

    /// <summary>A confirmed missing reference is an actionable field error.</summary>
    [Fact]
    public void MissingProviderReferencesAreErrors()
    {
        var diagnostic = Assert.Single(_validator.Validate(new("SchemaBinding.ContractKey", "Orders.Created", BindingReferenceResolution.NotFound)));
        Assert.Equal("SchemaBinding.ContractKey", diagnostic.FieldPath);
        Assert.Equal("BindingNotFound", diagnostic.Code);
        Assert.Equal(BindingDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("existing destination or contract", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Unavailable lookups cannot be mistaken for successful existence checks.</summary>
    [Fact]
    public void UnavailableProviderLookupsRequireWarnings()
    {
        var diagnostic = Assert.Single(_validator.Validate(new("SchemaBinding.ContractKey", "Orders.Created", BindingReferenceResolution.Unavailable)));
        Assert.Equal("BindingLookupUnavailable", diagnostic.Code);
        Assert.Equal(BindingDiagnosticSeverity.Warning, diagnostic.Severity);
    }

    /// <summary>Rejects unsupported lookup outcomes instead of silently claiming validation.</summary>
    [Fact]
    public void UnknownLookupStatusIsAnError()
    {
        var diagnostic = Assert.Single(_validator.Validate(new("Configuration.Topic", "Orders.Created", (BindingReferenceResolution)999)));
        Assert.Equal("BindingResolutionInvalid", diagnostic.Code);
        Assert.Equal(BindingDiagnosticSeverity.Error, diagnostic.Severity);
    }

    /// <summary>Rejects a missing request at the public contract boundary.</summary>
    [Fact]
    public void MissingRequestIsRejected()
        => Assert.Throws<ArgumentNullException>(() => _validator.Validate(null!));
}
