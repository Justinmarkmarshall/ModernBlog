using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace ModernBlog.Api.Infrastructure;

internal sealed class UserInfoClient(IOptionsMonitor<JwtBearerOptions> options, IHttpClientFactory clients,
    IdentityTelemetry telemetry)
{
    public async Task<ExternalProfile?> FetchAsync(HttpContext context, string scheme, ExternalKey identity)
    {
        var start = Stopwatch.GetTimestamp();
        ExternalProfile? Failure(string reason)
        {
            telemetry.UserInfoResult(reason, start);
            return null;
        }

        var ct = context.RequestAborted;
        using var client = clients.CreateClient("UserInfo");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(client.Timeout);
        var fetching = false;
        try
        {
            var jwt = options.Get(scheme);
            var metadata = await jwt.ConfigurationManager!.GetConfigurationAsync(deadline.Token);
            if (string.IsNullOrWhiteSpace(metadata.UserInfoEndpoint)) return Failure("endpoint_unavailable");
            if (metadata.Issuer != identity.Issuer ||
                !Uri.TryCreate(metadata.UserInfoEndpoint, UriKind.Absolute, out var endpoint) ||
                endpoint.UserInfo.Length != 0 || endpoint.Fragment.Length != 0 ||
                (endpoint.Scheme != "https" && (jwt.RequireHttpsMetadata ||
                    endpoint.GetLeftPart(UriPartial.Authority) != new Uri(identity.Issuer).GetLeftPart(UriPartial.Authority))))
                return Failure("untrusted_endpoint");

            fetching = true;
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                context.Request.Headers.Authorization.ToString()["Bearer ".Length..].Trim());
            using var response = await client.SendAsync(request, deadline.Token);
            if (!response.IsSuccessStatusCode) return Failure("http_" + (int)response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(deadline.Token),
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = body.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Failure("malformed_response");
            if (!root.TryGetProperty("sub", out var sub) || sub.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(sub.GetString())) return Failure("missing_subject");
            if (sub.GetString() != identity.Subject) return Failure("subject_mismatch");

            string? Field(string name)
            {
                if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
                if (value.ValueKind != JsonValueKind.String) throw new JsonException();
                return ExternalProfile.Clean(value.GetString());
            }

            var email = Field("email");
            bool? verified = null;
            if (root.TryGetProperty("email_verified", out var flag) && flag.ValueKind != JsonValueKind.Null)
            {
                if (flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Failure("malformed_response");
                if (email != null) verified = flag.GetBoolean();
            }
            var profile = new ExternalProfile(email, verified, Field("name") ?? Field("preferred_username"));
            telemetry.UserInfoResult("success", start);
            return profile;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Failure("timeout"); }
        catch (JsonException) { return Failure("malformed_response"); }
        catch (HttpRequestException) { return Failure(fetching ? "transport_error" : "discovery_error"); }
        catch (Exception) when (!ct.IsCancellationRequested) { return Failure(fetching ? "request_failed" : "discovery_error"); }
    }
}
