using System.Threading.Channels;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Email;

/// <summary>SMTP settings (section <c>Email</c>, Q11). Development and E2E point at Mailpit; Production must set them.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>SMTP host; empty means "not configured" (refused at start-up in Production, ADR-0024).</summary>
    public string? Host { get; set; }

    public int Port { get; set; } = 1025;

    /// <summary><c>None</c> (Mailpit), <c>StartTls</c> or <c>SslOnConnect</c>.</summary>
    public string Security { get; set; } = "None";

    public string? UserName { get; set; }

    public string? Password { get; set; }

    public string FromAddress { get; set; } = "no-reply@example.invalid";

    /// <summary>The sender's display name; defaults to the product name (<c>Product:Name</c>).</summary>
    public string? FromName { get; set; }

    /// <summary>The product name from <c>Product:Name</c> (ADR-0019), used in subjects and texts.</summary>
    public string ProductName { get; set; } = string.Empty;

    /// <summary>Messages waiting for the sender; a full queue refuses new ones (their status is <c>Failed</c>).</summary>
    public int QueueCapacity { get; set; } = 200;

    /// <summary>Send attempts per message before it is marked <c>Failed</c>.</summary>
    public int Attempts { get; set; } = 3;

    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host);
}

/// <summary>Delivery state of a message, as the staff UI shows it (invitation e-mail failed → resend).</summary>
public enum EmailDeliveryStatus
{
    Queued,
    Sent,
    Failed,
}

/// <summary>
/// One message to send. The bodies carry a secret link (invitation, password reset): they live only in this object, in
/// memory, until sent (ADR-0024) — never in the database, a log or an exception message. <paramref name="Kind"/> picks the
/// status sink; <paramref name="DeliveryKey"/> is the hex SHA-256 of the secret (not the secret itself), so the sink finds
/// the row it belongs to; <paramref name="TenantId"/> is the tenant the sink writes in (null for global rows).
/// </summary>
public sealed record OutgoingEmail(string Kind, string DeliveryKey, Guid? TenantId, string To, string Subject, string TextBody, string HtmlBody)
{
    // Records print every property: the recipient and the link must never reach a log.
    public override string ToString() => $"OutgoingEmail {{ Kind = {Kind}, DeliveryKey = {DeliveryKey[..Math.Min(8, DeliveryKey.Length)]}… }}";
}

/// <summary>Sends one message now (MailKit over SMTP); throws when it cannot.</summary>
public interface IEmailSender
{
    Task SendAsync(OutgoingEmail message, CancellationToken cancellationToken);
}

/// <summary>
/// The bounded in-memory queue between a committed command and the SMTP server (ADR-0024). A command enqueues after its
/// unit of work committed; the sender runs in the background, so a request never waits for SMTP and its response time
/// does not depend on whether a message was sent.
/// </summary>
public interface IMailOutbox
{
    /// <summary>Queues <paramref name="message"/>; <see langword="false"/> when the queue is full (the caller records <c>Failed</c>).</summary>
    bool TryEnqueue(OutgoingEmail message);
}

/// <summary>
/// Records the delivery state of the messages of one <see cref="Kind"/> (e.g. the invitation row with that token hash).
/// Implemented by the module that owns the rows; called by the background sender in a scope of its own.
/// </summary>
public interface IEmailDeliveryStatusSink
{
    string Kind { get; }

    Task RecordAsync(IServiceProvider services, string deliveryKey, Guid? tenantId, EmailDeliveryStatus status, CancellationToken cancellationToken);
}

internal sealed class MailQueue(IOptions<EmailOptions> options) : IMailOutbox
{
    private readonly Channel<OutgoingEmail> _channel = Channel.CreateBounded<OutgoingEmail>(
        new BoundedChannelOptions(Math.Max(1, options.Value.QueueCapacity)) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    public ChannelReader<OutgoingEmail> Reader => _channel.Reader;

    public bool TryEnqueue(OutgoingEmail message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _channel.Writer.TryWrite(message);
    }
}

internal sealed class MailKitEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(OutgoingEmail message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var settings = options.Value;
        if (settings.Host is not { Length: > 0 } host)
        {
            throw new InvalidOperationException("E-mail is not configured (Email:Host).");
        }

        using var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(settings.FromName ?? settings.ProductName, settings.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var client = new SmtpClient();
        var security = settings.Security switch
        {
            "StartTls" => SecureSocketOptions.StartTls,
            "SslOnConnect" => SecureSocketOptions.SslOnConnect,
            _ => SecureSocketOptions.None,
        };
        await client.ConnectAsync(host, settings.Port, security, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(settings.UserName))
        {
            await client.AuthenticateAsync(settings.UserName, settings.Password ?? string.Empty, cancellationToken).ConfigureAwait(false);
        }

        await client.SendAsync(new SendRequest(mime), cancellationToken).ConfigureAwait(false);
        await client.DisconnectAsync(quit: true, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Sends queued messages one by one with a few attempts and records <c>Sent</c> or <c>Failed</c> through the kind's sink.
/// Logs carry the kind, the first characters of the delivery key and the exception type — never the recipient, the
/// link or an SMTP error text (which can quote the recipient).
/// </summary>
internal sealed partial class MailDeliveryService(
    MailQueue queue,
    IEmailSender sender,
    IEnumerable<IEmailDeliveryStatusSink> sinks,
    IServiceScopeFactory scopes,
    IOptions<EmailOptions> options,
    ILogger<MailDeliveryService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            var status = await SendAsync(message, stoppingToken).ConfigureAwait(false);
            await RecordAsync(message, status, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task<EmailDeliveryStatus> SendAsync(OutgoingEmail message, CancellationToken cancellationToken)
    {
        var attempts = Math.Max(1, options.Value.Attempts);
        var key = Short(message.DeliveryKey);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                await sender.SendAsync(message, cancellationToken).ConfigureAwait(false);
                LogSent(logger, message.Kind, key);
                return EmailDeliveryStatus.Sent;
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogAttemptFailed(logger, message.Kind, key, attempt, attempts, exception.GetType().Name);
                if (attempt < attempts)
                {
                    await Task.Delay(options.Value.RetryDelay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return EmailDeliveryStatus.Failed;
    }

    private async Task RecordAsync(OutgoingEmail message, EmailDeliveryStatus status, CancellationToken cancellationToken)
    {
        var key = Short(message.DeliveryKey);
        if (sinks.FirstOrDefault(candidate => candidate.Kind == message.Kind) is not { } sink)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await sink.RecordAsync(scope.ServiceProvider, message.DeliveryKey, message.TenantId, status, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogStatusFailed(logger, message.Kind, key, exception.GetType().Name);
        }
    }

    private static string Short(string key) => key.Length <= 8 ? key : key[..8];

    [LoggerMessage(Level = LogLevel.Information, Message = "E-mail {Kind} {DeliveryKey}… sent")]
    private static partial void LogSent(ILogger logger, string kind, string deliveryKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "E-mail {Kind} {DeliveryKey}… attempt {Attempt}/{Attempts} failed: {ExceptionType}")]
    private static partial void LogAttemptFailed(ILogger logger, string kind, string deliveryKey, int attempt, int attempts, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "E-mail {Kind} {DeliveryKey}… status could not be recorded: {ExceptionType}")]
    private static partial void LogStatusFailed(ILogger logger, string kind, string deliveryKey, string exceptionType);
}

public static class EmailServiceCollectionExtensions
{
    /// <summary>
    /// Registers the mail queue, the MailKit sender and the background delivery (ADR-0024). In Production the API refuses
    /// to start without <c>Email:Host</c> (Q11); elsewhere an unconfigured sender fails each message (status <c>Failed</c>).
    /// </summary>
    public static IServiceCollection AddEmail(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .PostConfigure(options => options.ProductName = configuration["Product:Name"] ?? options.ProductName)
            .Validate(options => !environment.IsProduction() || options.IsConfigured, "Email:Host must be set in Production (invitations and password resets send e-mail).")
            .Validate(options => options.QueueCapacity > 0 && options.Attempts > 0, "Email:QueueCapacity and Email:Attempts must be positive.")
            .Validate(options => options.Security is "None" or "StartTls" or "SslOnConnect", "Email:Security must be None, StartTls or SslOnConnect.")
            .ValidateOnStart();
        services.TryAddSingleton<MailQueue>();
        services.TryAddSingleton<IMailOutbox>(provider => provider.GetRequiredService<MailQueue>());
        services.TryAddSingleton<IEmailSender, MailKitEmailSender>();
        services.AddHostedService<MailDeliveryService>();
        return services;
    }
}
