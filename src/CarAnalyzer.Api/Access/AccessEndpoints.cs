using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CarAnalyzer.Api.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CarAnalyzer.Api.Access;

internal static class AccessEndpoints
{
    internal const string CsrfHeaderName = "X-CSRF-Token";
    internal sealed record RequiresCsrf;

    private static readonly EmailAddressAttribute EmailValidator = new();

    public static void MapAccessEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Authentication");
        auth.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken }))
            .AllowAnonymous();
        auth.MapPost("/login", LoginAsync).AllowAnonymous()
            .WithCsrfValidation()
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized);
        auth.MapPost("/logout", async (SignInManager<IdentityUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).WithCsrfValidation()
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized);

        auth.MapGet("/me", async (ClaimsPrincipal principal, UserManager<IdentityUser> users) =>
        {
            var user = await users.GetUserAsync(principal);
            return user is null
                ? Results.Unauthorized()
                : Results.Ok(new { user.Id, user.Email, roles = await users.GetRolesAsync(user) });
        }).Produces(StatusCodes.Status401Unauthorized);

        app.MapGroup("/api/admin")
            .WithTags("Administration")
            .RequireAuthorization(policy => policy.RequireRole(Roles.Admin))
            .MapPost("/users", CreateUserAsync)
            .WithCsrfValidation()
            .Produces(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict);
    }

    internal static RouteHandlerBuilder WithCsrfValidation(this RouteHandlerBuilder endpoint) =>
        endpoint.WithMetadata(new RequiresCsrf())
            .AddEndpointFilter(ValidateCsrfAsync)
            .Produces(StatusCodes.Status400BadRequest);

    private static async Task<IResult> LoginAsync(
        Credentials input, UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn)
    {
        var email = input.Email?.Trim();
        if (!ValidCredentials(email, input.Password))
        {
            return Results.Unauthorized();
        }

        var user = await users.FindByEmailAsync(email!);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        var result = await signIn.PasswordSignInAsync(user, input.Password!, isPersistent: false, lockoutOnFailure: true);
        return result.Succeeded ? Results.NoContent() : Results.Unauthorized();
    }

    private static async Task<IResult> CreateUserAsync(
        Credentials input, UserManager<IdentityUser> users, AppDbContext db, CancellationToken cancellationToken)
    {
        var email = input.Email?.Trim();
        if (!ValidCredentials(email, input.Password))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["credentials"] = ["Укажите корректный email и пароль."],
            });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = new IdentityUser { UserName = email, Email = email };
        IdentityResult creation;
        try
        {
            creation = await users.CreateAsync(user, input.Password!);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UserNameIndex" })
        {
            return DuplicateUser();
        }

        if (!creation.Succeeded)
        {
            var errors = creation.Errors.ToArray();
            if (errors.Any(error => error.Code is "DuplicateUserName" or "DuplicateEmail"))
            {
                return DuplicateUser();
            }

            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["credentials"] = errors.Select(error => error.Description).ToArray(),
            });
        }

        var assignedRole = await users.AddToRoleAsync(user, Roles.User);
        if (!assignedRole.Succeeded)
        {
            return Results.Problem("Не удалось назначить роль пользователя.");
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Json(new { user.Id, user.Email, role = Roles.User }, statusCode: StatusCodes.Status201Created);
    }

    private static bool ValidCredentials(string? email, string? password) =>
        email is { Length: > 0 and <= 254 } && EmailValidator.IsValid(email)
        && password is { Length: > 0 and <= 128 };

    private static IResult DuplicateUser() =>
        Results.Conflict(new { error = "Пользователь с таким email уже существует." });

    private static async ValueTask<object?> ValidateCsrfAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        if (!await antiforgery.IsRequestValidAsync(context.HttpContext))
        {
            return Results.BadRequest(new { error = "Укажите действующий X-CSRF-Token." });
        }

        return await next(context);
    }

    private sealed record Credentials(string? Email, string? Password);
}
