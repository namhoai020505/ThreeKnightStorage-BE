using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ThreeKnightStorage.Application.Interfaces;
using ThreeKnightStorage.Contracts.Common;
using ThreeKnightStorage.Contracts.Customer.AiSupport;
using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Controllers;

/// <summary>
/// Read-only AI guidance assistant endpoints for Three Knight Storage customers and guests.
/// Never performs ticket creation, booking, payment, transfer, or account mutations.
/// </summary>
[ApiController]
[AllowAnonymous]
public sealed class CustomerAiSupportController(ICustomerAiSupportService aiSupportService) : ControllerBase
{
    [HttpGet($"{AiSupportConstants.V1RoutePrefix}/greeting")]
    [HttpGet($"{AiSupportConstants.CustomerRoutePrefix}/greeting")]
    [ProducesResponseType(typeof(ApiResponse<AiSupportGreetingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetGreeting(
        [FromQuery] string? language = null,
        CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";

        var clientIdentifier = ResolveClientIdentifier();
        var result = await aiSupportService.GetGreetingAsync(language, cancellationToken, clientIdentifier);
        return Ok(ApiResponse<AiSupportGreetingDto>.Ok(result, "AI support greeting retrieved successfully."));
    }

    [HttpPost($"{AiSupportConstants.V1RoutePrefix}/chat")]
    [HttpPost($"{AiSupportConstants.CustomerRoutePrefix}/chat")]
    [ProducesResponseType(typeof(ApiResponse<AiSupportChatResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Chat(
        [FromBody] AiSupportChatRequest request,
        CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";

        var clientIdentifier = ResolveClientIdentifier();
        var result = await aiSupportService.ChatAsync(request, clientIdentifier, cancellationToken);
        return Ok(ApiResponse<AiSupportChatResponseDto>.Ok(result, "AI support response generated successfully."));
    }

    private string ResolveClientIdentifier()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            return $"{AiSupportConstants.ClientIdentifierPrefixes.User}{userId.Trim()}";
        }

        var forwarded = Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            var firstIp = forwarded.Split(',')[0].Trim();
            if (!string.IsNullOrWhiteSpace(firstIp))
            {
                return $"{AiSupportConstants.ClientIdentifierPrefixes.Ip}{firstIp}";
            }
        }

        var ip = HttpContext.Connection.RemoteIpAddress;
        if (ip is not null)
        {
            var normalized = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
            return $"{AiSupportConstants.ClientIdentifierPrefixes.Ip}{normalized}";
        }

        return AiSupportConstants.ClientIdentifierPrefixes.AnonymousFallback;
    }
}
