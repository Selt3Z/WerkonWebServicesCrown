using Crown.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);

// Потолок тела выше настройки (до 500 МБ), чтобы превышение лимита дошло до страницы, а не оборвалось 400.
const long uploadBodyLimit = 512L * 1024 * 1024;
// Матрицы «права» и «доступ к исполнителям»: каждая галочка — поле формы. Дефолт 1024 на проде даёт 400.
const int formValueLimit = 32_768;
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = uploadBodyLimit);
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = uploadBodyLimit;
    options.ValueCountLimit = formValueLimit;
});

builder.Services.AddRazorPages(options =>
{
    // Всё закрыто, кроме страниц входа/ошибок; роли проверяются атрибутами [Authorize(Roles = ...)] на PageModel.
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Login");
    options.Conventions.AllowAnonymousToPage("/BrandLogo");
    options.Conventions.AllowAnonymousToPage("/AccessDenied");
    options.Conventions.AllowAnonymousToPage("/Error");
})
.AddMvcOptions(options => options.MaxModelBindingCollectionSize = formValueLimit);

builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<AppTime>();

builder.Services
    .AddAuthentication(CrownAuthHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, CrownAuthHandler>(
        CrownAuthHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();

var apiBaseUrl = builder.Configuration["CrownApiBaseUrl"] ?? "http://localhost:5277/";
var apiBaseUri = new Uri(apiBaseUrl.EndsWith('/') ? apiBaseUrl : apiBaseUrl + "/");
builder.Services.AddHttpClient<CrownApiClient>(client =>
    {
        client.BaseAddress = apiBaseUri;
        // Импорт справочников (тысячи строк) + обычные CRUD; 60с давал ложный красный алерт после успешного commit.
        client.Timeout = TimeSpan.FromSeconds(180);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        // Cookie ведём вручную (прокидываем из браузера), встроенный контейнер не нужен.
        UseCookies = false,
        AllowAutoRedirect = false,
        // Внутренний API: системный/env-прокси здесь только мешает (на dev-машинах отдаёт 502).
        UseProxy = false
    });

// Без cookie — для публичного /brand-logo.
builder.Services.AddHttpClient("CrownApiAnonymous", client =>
    {
        client.BaseAddress = apiBaseUri;
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        UseProxy = false
    });

// Ключи DataProtection (antiforgery) переживают пересоздание контейнера, если смонтирован том.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    Directory.CreateDirectory(keysPath);
    builder.Services.AddDataProtection()
        .SetApplicationName("Crown.Web")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Web стоит только за своим Caddy во внутренней docker-сети.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();

// Слишком большое тело иначе отдаёт серую страницу 400/413. Возвращаем на форму с текстом ошибки.
app.UseStatusCodePages(async context =>
{
    var http = context.HttpContext;
    if (http.Response.StatusCode is not (StatusCodes.Status400BadRequest or StatusCodes.Status413PayloadTooLarge))
    {
        return;
    }

    if (!HttpMethods.IsPost(http.Request.Method)
        || http.Request.ContentType is null
        || !http.Request.ContentType.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase)
        || !http.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    var back = http.Request.Headers.Referer.ToString();
    if (!Uri.TryCreate(back, UriKind.Absolute, out var uri)
        || !string.Equals(uri.Host, http.Request.Host.Host, StringComparison.OrdinalIgnoreCase))
    {
        http.Response.Redirect("/");
        return;
    }

    http.Response.Cookies.Append(
        "Crown.UploadError",
        "Файл слишком большой и не был принят. Допустимый размер указан у поля загрузки.",
        new CookieOptions
        {
            MaxAge = TimeSpan.FromMinutes(2),
            Path = "/",
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            IsEssential = true
        });
    http.Response.Redirect(uri.PathAndQuery);
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
}

// HTTPS-редиректа нет намеренно: TLS терминирует Caddy.
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<PbiotCandidateGateMiddleware>();

app.MapHealthChecks("/health").AllowAnonymous();
// Старые закладки на «Календарь» ведут на «Сегодня».
app.MapGet("/calendar", (HttpContext ctx) => Results.Redirect("/today" + ctx.Request.QueryString));
app.MapRazorPages();

app.Run();

public partial class Program;
