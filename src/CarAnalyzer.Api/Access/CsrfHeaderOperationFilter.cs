using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace CarAnalyzer.Api.Access;

internal sealed class CsrfHeaderOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (!context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<AccessEndpoints.RequiresCsrf>().Any())
        {
            return;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = AccessEndpoints.CsrfHeaderName,
            In = ParameterLocation.Header,
            Required = true,
            Description = "Токен из GET /api/auth/csrf для текущей сессии.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
        });
    }
}
