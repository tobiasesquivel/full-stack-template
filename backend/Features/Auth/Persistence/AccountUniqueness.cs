using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TemplateApp.Features.Auth.Persistence;

internal static class AccountUniqueness
{
    public const string EmailIndex = "UniqueEmailIndex";
    private const string UserNameIndex = "UserNameIndex";

    public static bool IsEmailTaken(DbUpdateException exception) => Violates(exception, EmailIndex);

    public static bool IsUserNameTaken(DbUpdateException exception) => Violates(exception, UserNameIndex);

    private static bool Violates(DbUpdateException exception, string index) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } violation
        && violation.ConstraintName == index;
}
