namespace Krackend.Sagas.Orchestrations.Abstractions.Validation;

/// <summary>Describes the host's actual lookup outcome for an external reference.</summary>
public enum BindingReferenceResolution
{
    /// <summary>No provider lookup has verified this reference.</summary>
    Unverified,
    /// <summary>The configured provider verified that this reference exists.</summary>
    Found,
    /// <summary>The configured provider verified that this reference does not exist.</summary>
    NotFound,
    /// <summary>The configured provider could not complete the lookup.</summary>
    Unavailable
}
