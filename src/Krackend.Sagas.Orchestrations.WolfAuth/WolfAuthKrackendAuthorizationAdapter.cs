using Krackend.Sagas.Orchestrations.ControlPlane.Application.Authorization;

namespace Krackend.Sagas.Orchestrations.WolfAuth;

/// <summary>Delegates Krackend permission decisions to the host-configured WolfAuth evaluator.</summary>
public sealed class WolfAuthKrackendAuthorizationAdapter : IKrackendAuthorizationAdapter
{
    private readonly global::WolfAuth.IWolfAuthSubjectResolver _subjects;
    private readonly global::WolfAuth.IWolfAuthEvaluator _evaluator;

    /// <summary>Initializes the adapter with WolfAuth's subject resolver and evaluator.</summary>
    public WolfAuthKrackendAuthorizationAdapter(global::WolfAuth.IWolfAuthSubjectResolver subjects,
        global::WolfAuth.IWolfAuthEvaluator evaluator)
    {
        _subjects = subjects ?? throw new ArgumentNullException(nameof(subjects));
        _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));
    }

    /// <inheritdoc />
    public async ValueTask<bool> CanAsync(KrackendAuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Principal is null || string.IsNullOrWhiteSpace(request.Permission) ||
            !string.IsNullOrWhiteSpace(request.ResourceType) || !string.IsNullOrWhiteSpace(request.ResourceId))
            return false;

        var subject = await _subjects.ResolveAsync(request.Principal, cancellationToken);
        if (!subject.Succeeded || subject.Subject is null)
            return false;

        var evaluation = await _evaluator.CanAsync(global::WolfAuth.WolfAuthEvaluationContext.ForPermission(
            subject.Subject, new global::WolfAuth.WolfAuthPermissionKey(request.Permission)), cancellationToken);
        return evaluation.IsAllowed;
    }
}
