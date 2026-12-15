using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MoodBite.Controllers;
using MoodBite.Models;
using MoodBite.Services;
using MoodBite.Tests.TestSupport;

namespace MoodBite.Tests.Integration;

public class UserDataIsolationTests
{
    [Fact]
    public async Task Weight_delete_cannot_remove_another_users_record()
    {
        await using var provider = TestIdentity.CreateProvider();
        var owner = await TestIdentity.EnsureUserAsync(provider, "weight-owner", "weight-owner@example.test");
        var other = await TestIdentity.EnsureUserAsync(provider, "weight-other", "weight-other@example.test");
        var db = provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>();
        var log = new WeightLog { UserId = other.Id, Date = DateTime.Today, Weight = 80 };
        db.WeightLogs.Add(log);
        await db.SaveChangesAsync();

        var controller = new WeightController(
            db,
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            TestDb.Translation("en"));
        ControllerTestContext.Apply(controller, owner.Id);

        var result = Assert.IsType<JsonResult>(await controller.Delete(log.Id));
        var json = ControllerTestContext.JsonValue(result);

        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.NotNull(await db.WeightLogs.FindAsync(log.Id));
    }

    [Fact]
    public async Task Meal_plan_load_and_delete_cannot_cross_user_boundaries()
    {
        await using var provider = TestIdentity.CreateProvider();
        var owner = await TestIdentity.EnsureUserAsync(provider, "plan-owner", "plan-owner@example.test");
        var other = await TestIdentity.EnsureUserAsync(provider, "plan-other", "plan-other@example.test");
        var db = provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>();
        var plan = new MealPlan { UserId = other.Id, PlanJson = "{\"private\":\"sentinel\"}" };
        db.MealPlans.Add(plan);
        await db.SaveChangesAsync();

        var controller = new MealPlanController(
            db,
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            provider.GetRequiredService<MealPlanService>(),
            TestIdentity.CreateGeminiService(provider),
            TestDb.Translation("en"));
        ControllerTestContext.Apply(controller, owner.Id);

        var load = Assert.IsType<JsonResult>(await controller.Load(plan.Id));
        var loadJson = ControllerTestContext.JsonValue(load);
        Assert.False(loadJson.GetProperty("success").GetBoolean());
        Assert.DoesNotContain("sentinel", loadJson.GetRawText(), StringComparison.Ordinal);

        var delete = Assert.IsType<JsonResult>(await controller.Delete(plan.Id));
        var deleteJson = ControllerTestContext.JsonValue(delete);
        Assert.False(deleteJson.GetProperty("success").GetBoolean());
        Assert.NotNull(await db.MealPlans.FindAsync(plan.Id));
    }

    [Fact]
    public async Task Scanner_log_scan_cannot_read_or_mutate_another_users_scan()
    {
        await using var provider = TestIdentity.CreateProvider();
        var owner = await TestIdentity.EnsureUserAsync(provider, "scan-owner", "scan-owner@example.test");
        var other = await TestIdentity.EnsureUserAsync(provider, "scan-other", "scan-other@example.test");
        var db = provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>();
        var scan = new FoodScan { UserId = other.Id, FoodNameEn = "Private scan", Calories = 400 };
        db.FoodScans.Add(scan);
        await db.SaveChangesAsync();

        var controller = new ScannerController(
            db,
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            new FakeHttpClientFactory(new HttpClient(new ThrowingHttpMessageHandler())),
            TestIdentity.CreateGeminiService(provider));
        ControllerTestContext.Apply(controller, owner.Id);

        var result = Assert.IsType<JsonResult>(await controller.LogScan(scan.Id));
        var json = ControllerTestContext.JsonValue(result);

        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("not_found", json.GetProperty("error").GetString());
        Assert.False((await db.FoodScans.FindAsync(scan.Id))!.LoggedToDashboard);
        Assert.Empty(db.DayLogs);
    }

    [Fact]
    public async Task Scanner_rejects_disallowed_upload_type_before_persistence()
    {
        await using var provider = TestIdentity.CreateProvider();
        var owner = await TestIdentity.EnsureUserAsync(provider, "upload-owner", "upload-owner@example.test");
        var db = provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>();
        var handler = new CountingHttpMessageHandler();
        var controller = new ScannerController(
            db,
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            new FakeHttpClientFactory(new HttpClient(handler)),
            TestIdentity.CreateGeminiService(provider));
        ControllerTestContext.Apply(controller, owner.Id);
        var file = new FormFile(new MemoryStream(Encoding.UTF8.GetBytes("not an image")), 0, 12, "photo", "photo.exe")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/octet-stream"
        };

        var result = Assert.IsType<JsonResult>(await controller.AnalyzePhoto(file));
        var json = ControllerTestContext.JsonValue(result);

        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("invalid_type", json.GetProperty("error").GetString());
        Assert.Empty(db.FoodScans);
        Assert.Equal(0, handler.CallCount);
    }

    private sealed class ThrowingHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("should not be called");
    }

    private sealed class CountingHttpMessageHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            throw new InvalidOperationException("unexpected external call");
        }
    }
}
