using EngConnect.Entities.Entities;
using EngConnect.Services.Services.Mail;
using EngConnect.Services.Services.Outbox.Common;
using EngConnect.Services.Services.Outbox.Email;
using NSubstitute;
using System.Text.Json;

namespace EngConnect.Services.Tests.Services.Outbox;

public class EmailOutboxHandlerTests
{
    private readonly IEmailService _email = Substitute.For<IEmailService>();
    private readonly EmailOutboxHandler _sut;

    public EmailOutboxHandlerTests()
    {
        _sut = new EmailOutboxHandler(_email);
    }

    [Fact]
    public void EventType_UsesEmailOutboxType() => Assert.Equal(OutboxMessageTypes.Email, _sut.EventType);

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("{}")] 
    public async Task HandleAsync_RejectsInvalidPayload(string payload)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.HandleAsync(payload));
    }

    [Fact]
    public async Task HandleAsync_SendsEmailFromValidPayload()
    {
        var payload = JsonSerializer.Serialize(new EmailOutboxPayload
        {
            ToEmail = "person@example.com",
            Subject = "subject",
            HtmlContent = "<p>body</p>"
        });

        await _sut.HandleAsync(payload);

        await _email.Received(1).SendEmailAsync("person@example.com", "subject", "<p>body</p>", Arg.Any<CancellationToken>());
    }
}
