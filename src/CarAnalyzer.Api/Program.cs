using CarAnalyzer.Api.Access;
using CarAnalyzer.Api.Assessments;
using CarAnalyzer.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Configure ConnectionStrings:Postgres.");
var postgres = new NpgsqlConnectionStringBuilder(connectionString);
if (builder.Configuration["PostgresPassword"] is { } password)
{
    postgres.Password = password;
}

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(postgres.ConnectionString));
builder.Services.AddSingleton<PhotoStorage>();
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = PhotoStorage.MaxFileBytes + 64 * 1024);
builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 12;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
    .AddEntityFrameworkStores<AppDbContext>();

var secureCookies = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "CarAnalyzer.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = secureCookies;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = AccessEndpoints.CsrfHeaderName;
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = secureCookies;
});

builder.Services.AddAuthorizationBuilder()
    .AddFallbackPolicy("Authenticated", policy => policy.RequireAuthenticatedUser());

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "CarAnalyzer API",
            Version = "v1",
            Description = "Получите токен через GET /api/auth/csrf и передайте его в POST-запросе. После входа или выхода получите новый токен."
        });
        options.OperationFilter<CsrfHeaderOperationFilter>();
    });
}

var app = builder.Build();
await IdentitySetup.InitializeAsync(app.Services, app.Configuration, app.Lifetime.ApplicationStopping);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("v1/swagger.json", "CarAnalyzer v1"));
}

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapAccessEndpoints();
app.MapAssessmentEndpoints();
app.Run();
