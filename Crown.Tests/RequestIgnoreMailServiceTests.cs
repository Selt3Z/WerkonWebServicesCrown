using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Crown.Domain;
using Crown.Infrastructure.HostOps;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Mail;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Settings;

namespace Crown.Tests;

public sealed class RequestIgnoreMailServiceTests
{
    [Fact]
    public async Task RedRequest_SendsOnce_WhenNotifyDepartmentHasEmail()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 180, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);

        Assert.Single(host.Sender.Sent);
        Assert.Contains("без внимания", host.Sender.Sent[0].Subject);
        Assert.Contains("120 мин.", host.Sender.Sent[0].Body);
        Assert.Equal("boss@example.com", host.Sender.Sent[0].To);
        Assert.NotNull((await host.Db.ServiceRequests.SingleAsync()).IgnoreAckMailSentAt);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Single(host.Sender.Sent);
    }

    [Fact]
    public async Task RedRequest_SkipsSend_WhenRecipientEmailEmpty()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", email: null);
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 180, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);

        Assert.Empty(host.Sender.Sent);
        Assert.Null((await host.Db.ServiceRequests.SingleAsync()).IgnoreAckMailSentAt);
    }

    [Fact]
    public async Task GreenRequest_SendsWorkMail_AfterAckWindow()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 300, acknowledged: true, ackMinutesAgo: 180);

        await host.Service.RunAsync(CancellationToken.None);

        Assert.Single(host.Sender.Sent);
        Assert.Contains("не взята в работу", host.Sender.Sent[0].Subject);
        Assert.Contains("120 мин.", host.Sender.Sent[0].Body);
        Assert.NotNull((await host.Db.ServiceRequests.SingleAsync()).IgnoreWorkMailSentAt);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Single(host.Sender.Sent);
    }

    [Fact]
    public async Task MinutesZero_DisablesChecks()
    {
        await using var host = await MailHost.CreateAsync();
        await host.Settings.SetRequestIgnoreCheckMinutesAsync(0);
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 600, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
    }

    [Fact]
    public async Task RecentSubmitted_DoesNotSend()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 30, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
    }

    [Fact]
    public async Task ThresholdReachedInMinutes_Sends()
    {
        await using var host = await MailHost.CreateAsync();
        await host.Settings.SetRequestIgnoreCheckMinutesAsync(45);
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 45, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);

        Assert.Single(host.Sender.Sent);
        Assert.Contains("45 мин.", host.Sender.Sent[0].Body);
    }

    [Fact]
    public async Task RecentAck_DoesNotSendWorkMail()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 300, acknowledged: true, ackMinutesAgo: 20);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
        Assert.Null((await host.Db.ServiceRequests.SingleAsync()).IgnoreWorkMailSentAt);
    }

    [Fact]
    public async Task AckedAfterRedMail_SendsSecondWorkMail()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 300, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Single(host.Sender.Sent);
        Assert.Contains("без внимания", host.Sender.Sent[0].Subject);

        var request = await host.Db.ServiceRequests.SingleAsync();
        request.Acknowledged = true;
        request.AcknowledgedAt = DateTimeOffset.UtcNow.AddMinutes(-180);
        await host.Db.SaveChangesAsync();

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Equal(2, host.Sender.Sent.Count);
        Assert.Contains("не взята в работу", host.Sender.Sent[1].Subject);
        Assert.NotNull((await host.Db.ServiceRequests.SingleAsync()).IgnoreWorkMailSentAt);
    }

    [Fact]
    public async Task InProgress_DoesNotSend()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(
            executor.Id,
            submittedMinutesAgo: 600,
            acknowledged: false,
            status: ServiceRequestStatus.InProgress);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
    }

    [Fact]
    public async Task InactiveRecipient_DoesNotSend()
    {
        await using var host = await MailHost.CreateAsync();
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        recipient.IsActive = false;
        Assert.True((await host.Users.UpdateAsync(recipient)).Succeeded);
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 180, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
        Assert.Null((await host.Db.ServiceRequests.SingleAsync()).IgnoreAckMailSentAt);
    }

    [Fact]
    public async Task NoNotifyRecipient_DoesNotSend()
    {
        await using var host = await MailHost.CreateAsync();
        var executor = await host.AddDepartmentAsync("shop", email: "shop@example.com");
        host.AddRequest(executor.Id, submittedMinutesAgo: 180, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
    }

    [Fact]
    public async Task SmtpNotConfigured_DoesNotSend()
    {
        await using var host = await MailHost.CreateAsync(configureSmtp: false);
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 180, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
        Assert.Null((await host.Db.ServiceRequests.SingleAsync()).IgnoreAckMailSentAt);
    }

    [Fact]
    public async Task SendFailure_DoesNotMarkSent()
    {
        await using var host = await MailHost.CreateAsync();
        host.Sender.FailNext = true;
        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        host.AddRequest(executor.Id, submittedMinutesAgo: 180, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
        Assert.Null((await host.Db.ServiceRequests.SingleAsync()).IgnoreAckMailSentAt);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Single(host.Sender.Sent);
        Assert.NotNull((await host.Db.ServiceRequests.SingleAsync()).IgnoreAckMailSentAt);
    }

    [Fact]
    public async Task LegacyHoursSetting_UsesConvertedMinutesThreshold()
    {
        await using var host = await MailHost.CreateAsync(seedMinutes: false);
        host.Db.AppSettings.Add(new Crown.Domain.Entities.AppSetting
        {
            Key = AppSettingKeys.RequestIgnoreCheckHours,
            Value = "2"
        });
        await host.Db.SaveChangesAsync();

        var recipient = await host.AddDepartmentAsync("boss", "boss@example.com");
        var executor = await host.AddDepartmentAsync("shop", email: null, notifyId: recipient.Id);
        // 90 минут: при ошибочном чтении «2» как минут письмо ушло бы, при 120 мин — нет.
        host.AddRequest(executor.Id, submittedMinutesAgo: 90, acknowledged: false);

        await host.Service.RunAsync(CancellationToken.None);
        Assert.Empty(host.Sender.Sent);
        Assert.Equal(120, await host.Settings.GetRequestIgnoreCheckMinutesAsync());
    }

    private sealed class MailHost : IAsyncDisposable
    {
        private readonly ServiceProvider _sp;

        private MailHost(ServiceProvider sp)
        {
            _sp = sp;
            Db = sp.GetRequiredService<AppDbContext>();
            Users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            Settings = sp.GetRequiredService<AppSettingsService>();
            Sender = sp.GetRequiredService<FakeMailSender>();
            Service = sp.GetRequiredService<RequestIgnoreMailService>();
        }

        public AppDbContext Db { get; }
        public UserManager<ApplicationUser> Users { get; }
        public AppSettingsService Settings { get; }
        public FakeMailSender Sender { get; }
        public RequestIgnoreMailService Service { get; }

        public static async Task<MailHost> CreateAsync(bool configureSmtp = true, bool seedMinutes = true)
        {
            var dbName = "mail-" + Guid.NewGuid().ToString("N");
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDataProtection();
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
            services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(o =>
                {
                    o.User.RequireUniqueEmail = false;
                    o.Password.RequireNonAlphanumeric = false;
                    o.Password.RequireUppercase = false;
                })
                .AddEntityFrameworkStores<AppDbContext>()
                .AddDefaultTokenProviders();

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AppTimeZone"] = "UTC",
                    ["System:PublicHostname"] = "crown.local"
                })
                .Build();
            services.AddSingleton<IConfiguration>(config);
            services.AddSingleton(SettingsHarnessTime(config));
            services.AddScoped<AppSettingsService>();
            services.AddSingleton(Options.Create(new HostOpsOptions
            {
                RepositoryPath = Path.Combine(Path.GetTempPath(), "crown-mail-" + Guid.NewGuid().ToString("N"))
            }));
            services.AddScoped<SmtpSettingsService>();
            services.AddSingleton<FakeMailSender>();
            services.AddSingleton<ISmtpMailSender>(sp => sp.GetRequiredService<FakeMailSender>());
            services.AddScoped<RequestIgnoreMailService>();

            var sp = services.BuildServiceProvider();
            var host = new MailHost(sp);
            if (seedMinutes)
            {
                await host.Settings.SetRequestIgnoreCheckMinutesAsync(120);
            }

            if (configureSmtp)
            {
                var smtp = sp.GetRequiredService<SmtpSettingsService>();
                await smtp.UpdateAsync(new Crown.Contracts.Settings.UpdateSmtpSettingsRequest
                {
                    Host = "smtp.test",
                    Port = 465,
                    UseSsl = true,
                    User = "from@example.com",
                    From = "from@example.com",
                    Password = "secret"
                }, CancellationToken.None);
            }

            return host;
        }

        public async Task<ApplicationUser> AddDepartmentAsync(string login, string? email, Guid? notifyId = null)
        {
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = login,
                DisplayName = login,
                Email = email,
                IgnoreNotifyUserId = notifyId,
                IsActive = true
            };
            var created = await Users.CreateAsync(user);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
            return user;
        }

        public void AddRequest(
            Guid executorId,
            int submittedMinutesAgo,
            bool acknowledged,
            int ackMinutesAgo = 0,
            ServiceRequestStatus status = ServiceRequestStatus.Submitted)
        {
            var now = DateTimeOffset.UtcNow;
            Db.ServiceRequests.Add(new Domain.Entities.ServiceRequest
            {
                Phone = "+7000",
                Body = "ignore-mail",
                InitiatorName = "Init",
                ExecutorName = "Exec",
                ExecutorUserId = executorId,
                SubmittedAt = now.AddMinutes(-submittedMinutesAgo),
                DueAt = now.AddDays(1),
                Status = status,
                Acknowledged = acknowledged,
                AcknowledgedAt = acknowledged ? now.AddMinutes(-ackMinutesAgo) : null
            });
            Db.SaveChanges();
        }

        public async ValueTask DisposeAsync()
        {
            await _sp.DisposeAsync();
        }

        private static Crown.Infrastructure.Time.AppTimeZone SettingsHarnessTime(IConfiguration config) =>
            new(config, NullLogger<Crown.Infrastructure.Time.AppTimeZone>.Instance);
    }

    private sealed class FakeMailSender : ISmtpMailSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = [];
        public bool FailNext { get; set; }

        public Task SendAsync(
            SmtpRuntimeSettings smtp,
            string to,
            string subject,
            string body,
            CancellationToken cancellationToken)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("smtp down");
            }

            Sent.Add((to, subject, body));
            return Task.CompletedTask;
        }
    }
}
