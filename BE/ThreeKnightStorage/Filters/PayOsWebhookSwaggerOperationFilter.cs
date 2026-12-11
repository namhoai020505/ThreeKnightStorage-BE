using System.Text.Json;
using Microsoft.OpenApi.Models;
using ThreeKnightStorage.Contracts.Customer.Payments;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ThreeKnightStorage.Filters;

/// <summary>
/// Renders the structured PayOS webhook schema in Swagger UI while keeping raw JsonElement binding at runtime
/// so HMAC-SHA256 verification sees the exact payload fields PayOS signed.
/// </summary>
public sealed class PayOsWebhookSwaggerOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var hasRawJsonBody = context.ApiDescription.ParameterDescriptions
            .Any(p => p.Type == typeof(JsonElement));
        if (!hasRawJsonBody || operation.RequestBody == null)
            return;

        var schema = context.SchemaGenerator.GenerateSchema(typeof(PayOsWebhookPayload), context.SchemaRepository);
        foreach (var mediaType in operation.RequestBody.Content.Values)
        {
            mediaType.Schema = schema;
        }
    }
}
