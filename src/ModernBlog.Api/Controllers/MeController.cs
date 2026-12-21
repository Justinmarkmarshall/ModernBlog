using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ModernBlog.Api.Contracts;
using ModernBlog.Api.Infrastructure;

namespace ModernBlog.Api.Controllers;

[ApiController]
public sealed class MeController(ICurrentUser currentUser) : ControllerBase
{
    /// <remarks>
    /// Capability discovery for clients. Informational only: every authoring endpoint still enforces
    /// authentication itself, so a client must never treat this response as an authorisation decision.
    /// </remarks>
    [HttpGet("api/me")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [EndpointSummary("Report whether the caller is authenticated and may use authoring endpoints.")]
    [EndpointDescription("Returns booleans only; no user identifier is exposed. Informational: the server enforces access on every request.")]
    [ProducesResponseType<MeResponse>(StatusCodes.Status200OK)]
    public MeResponse Get() => new(currentUser.IsAuthenticated, CanAuthor: currentUser.IsAuthenticated);
}
