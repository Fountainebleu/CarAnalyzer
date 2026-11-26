using CarAnalyzer.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CarAnalyzer.Api.Access;

internal static class IdentitySetup
{
    public static async Task InitializeAsync(
        IServiceProvider services, IConfiguration configuration, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        // Serialize initialization even if multiple app instances start together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(684509286)", cancellationToken);

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { Roles.User, Roles.Admin })
        {
            if (!await roles.RoleExistsAsync(role))
            {
                RequireSuccess(await roles.CreateAsync(new IdentityRole(role)));
            }
        }

        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if ((await users.GetUsersInRoleAsync(Roles.Admin)).Count == 0)
        {
            var email = configuration["BootstrapAdmin:Email"]?.Trim();
            var password = configuration["BootstrapAdmin:Password"];
            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                throw new InvalidOperationException("Set BootstrapAdmin:Email and BootstrapAdmin:Password for the first launch.");
            }

            if (email.Length > 254 || password.Length > 128)
            {
                throw new InvalidOperationException("BootstrapAdmin email or password exceeds the allowed length.");
            }

            var admin = new IdentityUser { UserName = email, Email = email };
            RequireSuccess(await users.CreateAsync(admin, password));
            RequireSuccess(await users.AddToRoleAsync(admin, Roles.Admin));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static void RequireSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            var codes = string.Join(", ", result.Errors.Select(error => error.Code));
            throw new InvalidOperationException($"Identity initialization failed ({codes}).");
        }
    }
}
