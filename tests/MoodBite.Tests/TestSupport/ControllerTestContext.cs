using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;

namespace MoodBite.Tests.TestSupport;

internal static class ControllerTestContext
{
    public static void Apply(ControllerBase controller, string userId, params string[] roles)
    {
        var httpContext = TestDb.HttpContextFor(userId, roles);
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("example.test");

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext,
            RouteData = new RouteData()
        };

        if (controller is Controller mvcController)
        {
            mvcController.TempData = new TempDataDictionary(httpContext, new TestTempDataProvider());
        }
    }

    public static JsonElement JsonValue(JsonResult result) =>
        JsonSerializer.SerializeToElement(result.Value, result.Value?.GetType() ?? typeof(object));
}

internal sealed class TestTempDataProvider : ITempDataProvider
{
    private readonly Dictionary<string, object> _data = new();

    public IDictionary<string, object> LoadTempData(HttpContext context) => _data;

    public void SaveTempData(HttpContext context, IDictionary<string, object> values)
    {
        _data.Clear();
        foreach (var pair in values)
        {
            _data[pair.Key] = pair.Value;
        }
    }
}
