using System.Collections.Concurrent;
using TemplateApp.Features.Auth.Contracts;
using TemplateApp.Shared.Domain;

namespace TemplateApp.Tests.Support;

internal sealed class CallerGrants : IAuthModule
{
    private static readonly ConcurrentDictionary<string, IReadOnlySet<string>> Granted = new(StringComparer.Ordinal);

    public static string New(params string[] permissions)
    {
        string callerId = Guid.NewGuid().ToString();
        Granted[callerId] = new HashSet<string>(permissions, StringComparer.Ordinal);
        return callerId;
    }

    public Task<bool> HasPermissionAsync(string userId, string permission, CancellationToken ct) =>
        Task.FromResult(Granted[userId].Contains(permission));

    public Task<bool> CanAccessAsync(string callerId, IOwnedResource resource, string permission, CancellationToken ct) =>
        Task.FromResult(resource.OwnerId == callerId || Granted[callerId].Contains(permission));

    public Task<UserAccountDetails?> FindAccountAsync(string authId, CancellationToken ct) =>
        Task.FromResult<UserAccountDetails?>(null);
}
