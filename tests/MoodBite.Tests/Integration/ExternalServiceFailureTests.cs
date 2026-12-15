using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MoodBite.Controllers;
using MoodBite.Models;
using MoodBite.Services;
using MoodBite.Tests.TestSupport;

namespace MoodBite.Tests.Integration;

public class ExternalServiceFailureTests
{
    [Fact]
    public async Task Scanner_timeout_is_mapped_to_a_safe_error_code()
    {
        await using var provider = TestIdentity.CreateProvider();
        var user = await TestIdentity.EnsureUserAsync(provider, "scanner-timeout", "scanner-timeout@example.test");
        var handler = new DelegateHttpMessageHandler((_, _) => throw new TaskCanceledException("timed out"));
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var controller = new ScannerController(
            provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            new FakeHttpClientFactory(client),
            TestIdentity.CreateGeminiService(provider));
        ControllerTestContext.Apply(controller, user.Id);

        var result = Assert.IsType<Microsoft.AspNetCore.Mvc.JsonResult>(await controller.Lookup("123"));
        var json = ControllerTestContext.JsonValue(result);

        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("timeout", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Scanner_malformed_openfoodfacts_json_is_not_leaked_to_the_client()
    {
        await using var provider = TestIdentity.CreateProvider();
        var user = await TestIdentity.EnsureUserAsync(provider, "scanner-malformed", "scanner-malformed@example.test");
        var handler = new DelegateHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{ malformed")
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
        var controller = new ScannerController(
            provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            new FakeHttpClientFactory(client),
            TestIdentity.CreateGeminiService(provider));
        ControllerTestContext.Apply(controller, user.Id);

        var result = Assert.IsType<Microsoft.AspNetCore.Mvc.JsonResult>(await controller.Lookup("123"));
        var json = ControllerTestContext.JsonValue(result);

        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("service_unavailable", json.GetProperty("error").GetString());
        Assert.DoesNotContain("malformed", json.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Gemini_retries_the_fallback_model_and_ignores_thought_parts()
    {
        await using var provider = TestIdentity.CreateProvider();
        var handler = new QueueHttpMessageHandler(
            new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("busy") },
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"candidates\":[{\"content\":{\"parts\":[{\"thought\":true,\"text\":\"internal\"},{\"text\":\"{\\\"days\\\":[]}\"}]}}]}")
            });
        var service = CreateGeminiService(provider, handler);

        var response = await service.GenerateMealPlanAsync(new HealthProfile
        {
            Age = 30,
            Gender = "female",
            Height = 165,
            Weight = 70,
            Goal = "maintain",
            ActivityLevel = "moderate",
            CalorieTarget = 1800
        }, "mediterranean", "en");

        Assert.Equal("{\"days\":[]}", response);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("gemini-2.5-flash:", handler.Requests[0]);
        Assert.Contains("gemini-2.5-flash-lite:", handler.Requests[1]);
    }

    [Fact]
    public async Task Gemini_malformed_success_payload_raises_a_parse_error_for_callers_to_handle()
    {
        await using var provider = TestIdentity.CreateProvider();
        var handler = new QueueHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"candidates\":[]}")
        });
        var service = CreateGeminiService(provider, handler);

        await Assert.ThrowsAsync<IndexOutOfRangeException>(async () =>
            await service.GenerateMealPlanAsync(new HealthProfile { CalorieTarget = 1800 }, "mediterranean", "en"));
    }

    private static GeminiService CreateGeminiService(IServiceProvider provider, HttpMessageHandler handler)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Gemini:ApiKey"] = "unit-test-key" })
            .Build();
        return new GeminiService(
            new HttpClient(handler),
            configuration,
            provider.GetRequiredService<ILogger<GeminiService>>(),
            provider.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
            new Microsoft.AspNetCore.Http.HttpContextAccessor());
    }

    private sealed class DelegateHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _handler;

        public DelegateHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> handler) => _handler = handler;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_handler(request, cancellationToken));
    }

    private sealed class QueueHttpMessageHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;
        public List<string> Requests { get; } = new();

        public QueueHttpMessageHandler(params HttpResponseMessage[] responses) => _responses = new Queue<HttpResponseMessage>(responses);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri?.ToString() ?? string.Empty);
            return Task.FromResult(_responses.Dequeue());
        }
    }
}
