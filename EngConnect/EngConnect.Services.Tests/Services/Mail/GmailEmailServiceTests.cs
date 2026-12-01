using EngConnect.Services.Services.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Mail;

public class GmailEmailServiceTests
{
    [Fact]
    public async Task SendEmailAsync_RejectsMissingRecipient()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["Smtp:Host"].Returns("localhost");
        configuration["Smtp:Port"].Returns("25");
        configuration["Smtp:EnableSsl"].Returns("false");
        configuration["Smtp:UserName"].Returns("user");
        configuration["Smtp:Password"].Returns("password");
        configuration["Smtp:FromEmail"].Returns("from@example.com");
        var sut = new GmailEmailService(configuration, Substitute.For<ILogger<GmailEmailService>>());

        await Assert.ThrowsAsync<ArgumentException>(() => sut.SendEmailAsync(" ", "subject", "body"));
    }

    [Fact]
    public async Task SendEmailAsync_PropagatesConfigurationFailure()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["Smtp:Host"].Returns("localhost");
        configuration["Smtp:Port"].Returns("25");
        configuration["Smtp:EnableSsl"].Returns("false");
        configuration["Smtp:UserName"].Returns("user");
        configuration["Smtp:Password"].Returns("password");
        configuration["Smtp:FromEmail"].Returns("invalid-address");
        var logger = Substitute.For<ILogger<GmailEmailService>>();
        var sut = new GmailEmailService(configuration, logger);

        await Assert.ThrowsAsync<FormatException>(() => sut.SendEmailAsync("to@example.com", "subject", "body"));
        logger.ReceivedWithAnyArgs().Log(
            LogLevel.Error,
            default,
            default!,
            default,
            default!);
    }

    [Fact]
    public async Task SendEmailAsync_RejectsMalformedRecipientAndLogsFailure()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["Smtp:Host"].Returns("localhost");
        configuration["Smtp:Port"].Returns("25");
        configuration["Smtp:EnableSsl"].Returns("false");
        configuration["Smtp:UserName"].Returns("user");
        configuration["Smtp:Password"].Returns("password");
        configuration["Smtp:FromEmail"].Returns("from@example.com");
        var logger = Substitute.For<ILogger<GmailEmailService>>();
        var sut = new GmailEmailService(configuration, logger);

        await Assert.ThrowsAsync<FormatException>(() => sut.SendEmailAsync("invalid-address", "subject", "body"));
        logger.ReceivedWithAnyArgs().Log(LogLevel.Error, default, default!, default, default!);
    }

    [Fact]
    public async Task SendEmailAsync_ReachesSendMailAsyncAndLogsOnConnectionFailure()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["Smtp:Host"].Returns("127.0.0.1");
        configuration["Smtp:Port"].Returns("2525");
        configuration["Smtp:EnableSsl"].Returns("false");
        configuration["Smtp:UserName"].Returns("user");
        configuration["Smtp:Password"].Returns("password");
        configuration["Smtp:FromEmail"].Returns("from@example.com");
        configuration["Smtp:FromName"].Returns("EngConnect Support");
        var logger = Substitute.For<ILogger<GmailEmailService>>();
        var sut = new GmailEmailService(configuration, logger);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            sut.SendEmailAsync("to@example.com", "subject", "<p>body</p>", CancellationToken.None));

        logger.ReceivedWithAnyArgs().Log(
            LogLevel.Error,
            default,
            default!,
            default,
            default!);
    }
}
