namespace HospitalityOS.BuildingBlocks.Security;

/// <summary>
/// The guest of the current request, from a validated guest JWT (ADR-0022): the guest access token it was exchanged for
/// and the stay that token is bound to. Both <see langword="null"/> for staff, anonymous callers and scopes without a
/// request. Handlers take the stay from here, never from a route or a body.
/// </summary>
public interface ICurrentGuest
{
    /// <summary>The guest access token (row id, not the secret).</summary>
    Guid? AccessTokenId { get; }

    /// <summary>The stay the guest belongs to.</summary>
    Guid? StayId { get; }
}

/// <summary>
/// Answers whether a guest access token still grants access: not revoked, not expired, and its stay still in house (G1).
/// Implemented by the module that owns guest access (FrontDesk, ADR-0022); the guest capability check calls it on every
/// guest request, inside the request's tenant context and before the endpoint's own unit of work.
/// </summary>
public interface IGuestAccessValidator
{
    Task<bool> IsActiveAsync(Guid accessTokenId, Guid stayId, CancellationToken cancellationToken);
}
