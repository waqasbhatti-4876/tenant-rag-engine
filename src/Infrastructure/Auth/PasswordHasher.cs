using Microsoft.AspNetCore.Identity;
using TenantRag.Application.Auth;

namespace TenantRag.Infrastructure.Auth;

/// <summary>ASP.NET Core Identity's hasher (PBKDF2, salted, many iterations), without the rest of Identity.</summary>
public sealed class PasswordHasher : IPasswordHasher
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object NoUser = new();

    public string Hash(string password) => Hasher.HashPassword(NoUser, password);

    public bool Verify(string passwordHash, string password) =>
        Hasher.VerifyHashedPassword(NoUser, passwordHash, password)
        != PasswordVerificationResult.Failed;
}
