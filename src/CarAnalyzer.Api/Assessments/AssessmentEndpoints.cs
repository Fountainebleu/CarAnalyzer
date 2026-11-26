using System.Security.Claims;
using System.Text.RegularExpressions;
using CarAnalyzer.Api.Access;
using CarAnalyzer.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CarAnalyzer.Api.Assessments;

internal static partial class AssessmentEndpoints
{
    public static void MapAssessmentEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/assessments").WithTags("Assessments").RequireAuthorization();
        group.MapPost("/", CreateAsync)
            // CSRF is checked by the shared header filter, as for authentication endpoints.
            .DisableAntiforgery()
            .WithCsrfValidation()
            .WithMetadata(new RequestSizeLimitAttribute(PhotoStorage.MaxFileBytes + 64 * 1024))
            .Produces<AssessmentResponse>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status413PayloadTooLarge);
        group.MapGet("/", async (ClaimsPrincipal principal, AppDbContext db,
            CancellationToken cancellationToken, int skip = 0, int take = 20) =>
        {
            if (skip < 0 || take is < 1 or > 100)
            {
                return Results.BadRequest(new { error = "skip >= 0, take от 1 до 100." });
            }

            var ownerId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var items = await db.Assessments.AsNoTracking().Where(x => x.OwnerId == ownerId)
                .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Skip(skip).Take(take).Include(x => x.Photos).ToListAsync(cancellationToken);
            return Results.Ok(items.Select(ToResponse));
        });
        group.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, AppDbContext db,
            CancellationToken cancellationToken) =>
        {
            var ownerId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var item = await db.Assessments.AsNoTracking().Include(x => x.Photos)
                .SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == ownerId, cancellationToken);
            return item is null ? Results.NotFound() : Results.Ok(ToResponse(item));
        });
        group.MapGet("/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId,
            ClaimsPrincipal principal, AppDbContext db, PhotoStorage storage, HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var ownerId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var photo = await db.Assessments.Where(x => x.Id == id && x.OwnerId == ownerId)
                .SelectMany(x => x.Photos).AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == photoId, cancellationToken);
            if (photo is null || !File.Exists(storage.GetPath(photo)))
            {
                return Results.NotFound();
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(storage.GetPath(photo), photo.ContentType);
        });
    }

    private static async Task<IResult> CreateAsync([FromForm] string vin, IFormFile photo,
        ClaimsPrincipal principal, AppDbContext db, PhotoStorage storage, CancellationToken cancellationToken)
    {
        var normalizedVin = vin.Trim().ToUpperInvariant();
        if (!VinPattern().IsMatch(normalizedVin))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["vin"] = ["VIN должен содержать 17 латинских букв и цифр, без I, O, Q."]
            });
        }

        Photo saved;
        try
        {
            saved = await storage.SaveAsync(photo, cancellationToken);
        }
        catch (InvalidPhotoException exception)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["photo"] = [exception.Message]
            });
        }

        var assessment = new Assessment
        {
            OwnerId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!,
            Vin = normalizedVin,
            Photos = [saved]
        };
        db.Assessments.Add(assessment);
        // Keep the stored file on ambiguous DB failures: the transaction may have committed.
        // A file without a DB reference can be removed by a later maintenance job.
        await db.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/assessments/{assessment.Id}", ToResponse(assessment));
    }

    private static AssessmentResponse ToResponse(Assessment item) => new(
        item.Id, item.Vin, item.Status, item.CreatedAt,
        item.Photos.Select(photo => new PhotoResponse(photo.Id, photo.Width, photo.Height,
            $"/api/assessments/{item.Id}/photos/{photo.Id}")).ToArray());

    [GeneratedRegex("^[A-HJ-NPR-Z0-9]{17}$", RegexOptions.CultureInvariant)]
    private static partial Regex VinPattern();

    internal sealed record AssessmentResponse(Guid Id, string Vin, string Status,
        DateTimeOffset CreatedAt, PhotoResponse[] Photos);
    internal sealed record PhotoResponse(Guid Id, int Width, int Height, string Url);
}
