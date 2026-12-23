extern alias CrownWeb;

using CrownWeb::Crown.Web.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Crown.Tests.Integration;

/// <summary>
/// Два in-memory хоста: Web ходит в TestServer API, cookie-пайплайн Web настоящий.
/// </summary>
public sealed class CrownWebFactory : WebApplicationFactory<CrownWeb::Program>
{
    private readonly CrownApiFactory _api;

    public CrownWebFactory(CrownApiFactory api) => _api = api;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // Handler всё равно уходит в TestServer; BaseAddress нужен для относительных URL клиента.
        builder.UseSetting("CrownApiBaseUrl", "http://localhost/");

        builder.ConfigureTestServices(services =>
        {
            // Подменяем только транспорт до API: UseCookies=false остаётся, cookie прокидывает CrownApiClient.
            services.AddHttpClient<CrownApiClient>()
                .ConfigurePrimaryHttpMessageHandler(() => _api.Server.CreateHandler());
            services.AddHttpClient("CrownApiAnonymous")
                .ConfigurePrimaryHttpMessageHandler(() => _api.Server.CreateHandler());
        });
    }
}
