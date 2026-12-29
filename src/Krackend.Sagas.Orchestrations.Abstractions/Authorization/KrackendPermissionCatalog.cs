namespace Krackend.Sagas.Orchestrations.Abstractions.Authorization;

/// <summary>Declares Krackend action permissions and default host role templates.</summary>
public sealed class KrackendPermissionCatalog
{
    /// <summary>Explicit support/administration grant that bypasses owner-team checks after an action grant.</summary>
    public const string OwnershipBypassKey = "krackend.ownership.bypass";
    private readonly IReadOnlyDictionary<string, string> _keys;

    /// <summary>Initializes the fixed action catalog without granting any role to a subject.</summary>
    public KrackendPermissionCatalog()
    {
        Permissions = new[]
        {
            "view", "create", "edit", "review", "approve", "reject", "deploy", "release", "push",
            "disable", "retire"
        }.Select(action => new KrackendPermissionDefinition(action, $"krackend.{action}")).ToArray();
        _keys = Permissions.ToDictionary(item => item.Action, item => item.Key, StringComparer.Ordinal);
        Roles = new[]
        {
            Role("viewer", "view"),
            Role("contributor", "view", "create", "edit", "review"),
            Role("reviewer", "view", "review", "approve", "reject"),
            Role("operator", "view", "deploy", "release", "push", "disable", "retire"),
            new KrackendRoleDefinition("administrator",
                Permissions.Select(item => item.Key).Append(OwnershipBypassKey).ToArray())
        };
    }

    /// <summary>Gets the declared action permissions.</summary>
    public IReadOnlyList<KrackendPermissionDefinition> Permissions { get; }

    /// <summary>Gets default role templates; hosts decide who receives them.</summary>
    public IReadOnlyList<KrackendRoleDefinition> Roles { get; }

    /// <summary>Gets the permission key for a declared action.</summary>
    public string ForAction(string action) => _keys.TryGetValue(action, out var key)
        ? key : throw new ArgumentOutOfRangeException(nameof(action));

    private KrackendRoleDefinition Role(string key, params string[] actions)
        => new(key, actions.Select(ForAction).ToArray());
}
