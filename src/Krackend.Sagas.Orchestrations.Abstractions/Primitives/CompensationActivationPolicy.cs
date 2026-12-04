namespace Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Determines when a compensation task related to multiple forward elements becomes eligible.
/// </summary>
public enum CompensationActivationPolicy
{
    /// <summary>
    /// The compensation task becomes eligible after any related forward element completed.
    /// </summary>
    AnyCompleted,

    /// <summary>
    /// The compensation task becomes eligible only after every related forward element completed.
    /// </summary>
    AllCompleted
}
