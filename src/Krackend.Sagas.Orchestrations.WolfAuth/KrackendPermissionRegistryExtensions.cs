using Krackend.Sagas.Orchestrations.Abstractions.Authorization;

namespace Krackend.Sagas.Orchestrations.WolfAuth;

/// <summary>Registers Krackend's action permissions and role templates with a host WolfAuth registry.</summary>
public static class KrackendPermissionRegistryExtensions
{
    /// <summary>Adds the Krackend catalog without assigning roles to any subject.</summary>
    public static global::WolfAuth.WolfAuthPermissionRegistryBuilder AddKrackendPermissions(
        this global::WolfAuth.WolfAuthPermissionRegistryBuilder registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var catalog = new KrackendPermissionCatalog();
        foreach (var permission in catalog.Permissions)
            registry.AddPermission(new global::WolfAuth.WolfAuthPermissionKey(permission.Key),
                $"Krackend {permission.Action}", $"Allows the Krackend {permission.Action} action.", "Krackend");
        registry.AddPermission(new global::WolfAuth.WolfAuthPermissionKey(KrackendPermissionCatalog.OwnershipBypassKey),
            "Krackend ownership bypass", "Allows an explicitly granted operator to access resources outside owner teams.", "Krackend");
        foreach (var role in catalog.Roles)
            registry.AddRole(new global::WolfAuth.WolfAuthRoleKey($"krackend-{role.Key}"),
                builder =>
                {
                    foreach (var key in role.PermissionKeys)
                        builder.AddPermission(new global::WolfAuth.WolfAuthPermissionKey(key));
                }, $"Krackend {role.Key}", $"Default Krackend {role.Key} role template.", isSystem: true);
        return registry;
    }
}
