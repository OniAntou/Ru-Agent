using System.Security.Cryptography;
using System.Text;
using RuBackend.Business.Settings;
using RuBackend.Providers.ChatGptPlan;

namespace RuBackend.Providers;

/// <summary>
/// The credential one provider request sends, and the revision that says which sign-in it
/// belongs to. For a stored key both come from the key. For the ChatGPT plan (ADR 0060) the
/// secret is a short-lived access token and the revision names the sign-in, so a token
/// refresh neither empties the model catalog nor invalidates a run's pin.
/// </summary>
internal static class ProviderCredentialReader
{
    public static async Task<(string Secret, string Revision)> ReadAsync(
        ProviderSelection selection, ICredentialStore credentials, ChatGptPlanSession? plan, CancellationToken ct)
    {
        if (selection.IsChatGptPlan)
        {
            var revision = plan is null ? string.Empty : await plan.ReadRevisionAsync(ct).ConfigureAwait(false);
            var token = revision.Length == 0 ? string.Empty : await plan!.GetAccessTokenAsync(ct).ConfigureAwait(false);
            return (token, Hash(revision));
        }

        var key = selection.Account is null
            ? string.Empty
            : await credentials.GetAsync("Ru", selection.Account, ct).ConfigureAwait(false) ?? string.Empty;
        return (key, Hash(key));
    }

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
