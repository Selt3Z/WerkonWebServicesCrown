extern alias CrownWeb;

using System.Net;
using CrownWeb::Crown.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crown.Tests;

public sealed class CrownApiClientForwardingTests
{
    [Fact]
    public async Task ApiCalls_CarryBrowserIp_NotIncomingHeader()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.15");
        context.Request.Headers["X-Forwarded-For"] = "1.2.3.4";
        var handler = new Recorder();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://api/") };
        var client = new CrownApiClient(
            http,
            new HttpContextAccessor { HttpContext = context },
            NullLogger<CrownApiClient>.Instance);

        await client.LoginAsync("test", "password");
        await client.GetAsync<object>("api/pbiot/info");

        Assert.Equal(["192.168.1.15", "192.168.1.15"], handler.ForwardedFor);
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public List<string> ForwardedFor { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ForwardedFor.Add(string.Join(',', request.Headers.GetValues("X-Forwarded-For")));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        }
    }
}
