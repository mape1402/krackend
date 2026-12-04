namespace Krackend.Sagas.Orchestrations.Abstractions.Primitives;

/// <summary>
/// Identifies a forward-roadmap element that can activate a compensation task.
/// </summary>
public enum ForwardElementType
{
    /// <summary>
    /// A forward task.
    /// </summary>
    Task,

    /// <summary>
    /// A trigger binding.
    /// </summary>
    Trigger
}
