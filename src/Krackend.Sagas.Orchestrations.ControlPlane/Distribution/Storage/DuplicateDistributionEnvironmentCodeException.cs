namespace Krackend.Sagas.Orchestrations.ControlPlane.Distribution.Storage;

/// <summary>Reports a repository-confirmed collision with another environment's code.</summary>
public sealed class DuplicateDistributionEnvironmentCodeException : InvalidOperationException
{
    /// <summary>Initializes the conflict using the code rejected by the repository.</summary>
    public DuplicateDistributionEnvironmentCodeException(string code)
        : base($"Environment code '{code}' is already registered.")
    {
        Code = code ?? throw new ArgumentNullException(nameof(code));
    }

    /// <summary>Gets the environment code that collided with an existing record.</summary>
    public string Code { get; }
}
