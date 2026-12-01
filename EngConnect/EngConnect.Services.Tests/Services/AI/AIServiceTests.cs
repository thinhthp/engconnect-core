using EngConnect.Services.Services.AI;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using System.Net;
using System.Text;

namespace EngConnect.Services.Tests.Services.AI;

public class AIServiceTests
{
    [Theory]
    [InlineData("ChatAsync")]
    [InlineData("GetHintAsync")]
    public async Task Methods_ReturnFallbackForUnsuccessfulResponse(string method)
    {
        var sut = CreateService(HttpStatusCode.ServiceUnavailable, "{}");

        var result = method == "ChatAsync"
            ? await sut.ChatAsync("question")
            : await sut.GetHintAsync("question");

        Assert.Contains("trouble connecting", result);
    }

    [Theory]
    [InlineData("ChatAsync")]
    [InlineData("GetHintAsync")]
    public async Task Methods_ReturnParsedTextForSuccessfulResponse(string method)
    {
        var sut = CreateService(HttpStatusCode.OK, "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"answer\"}]}}]}");

        var result = method == "ChatAsync"
            ? await sut.ChatAsync("question")
            : await sut.GetHintAsync("question");

        Assert.Equal("answer", result);
    }

    [Fact]
    public async Task ChatAsync_ReturnsFallbackForMalformedSuccessfulResponse()
    {
        var sut = CreateService(HttpStatusCode.OK, "{}");

        Assert.Contains("couldn't process", await sut.ChatAsync("question"));
    }

    [Fact]
    public async Task GetHintAsync_ReturnsFallbackForMalformedSuccessfulResponse()
    {
        var sut = CreateService(HttpStatusCode.OK, "{}");

        Assert.Contains("couldn't process", await sut.GetHintAsync("question"));
    }

    private static AIService CreateService(HttpStatusCode statusCode, string body)
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["Gemini:ApiKey"].Returns("test-key");
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        });

        return new AIService(configuration, new HttpClient(handler));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responseFactory(request));
        }
    }
}
