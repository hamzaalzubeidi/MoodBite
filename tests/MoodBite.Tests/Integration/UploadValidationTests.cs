using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using MoodBite.Controllers;
using MoodBite.Models;
using MoodBite.Services;
using MoodBite.Tests.TestSupport;

namespace MoodBite.Tests.Integration;

public class UploadValidationTests
{
    [Fact]
    public async Task Profile_rejects_an_unsupported_extension_without_updating_the_user()
    {
        await using var provider = TestIdentity.CreateProvider();
        var user = await TestIdentity.EnsureUserAsync(provider, "profile-upload", "profile-upload@example.test");
        var controller = new ProfileController(
            provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>(),
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            TestDb.Translation("en"),
            new ImageUploadService());
        ControllerTestContext.Apply(controller, user.Id);
        var file = File("payload", "avatar.svg", "image/svg+xml");

        var result = await controller.UploadPicture(file);

        Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectToActionResult>(result);
        Assert.Null((await provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>().FindByIdAsync(user.Id))!.ProfilePicture);
        Assert.True(controller.TempData.ContainsKey("Error"));
    }

    [Fact]
    public async Task Progress_rejects_an_unsupported_content_type_without_creating_an_entry()
    {
        await using var provider = TestIdentity.CreateProvider();
        var user = await TestIdentity.EnsureUserAsync(provider, "progress-upload", "progress-upload@example.test");
        var db = provider.GetRequiredService<MoodBite.Data.ApplicationDbContext>();
        var controller = new ProgressController(
            db,
            provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(),
            TestDb.Translation("en"));
        ControllerTestContext.Apply(controller, user.Id);
        var file = File("payload", "progress.txt", "text/plain");

        var result = await controller.Add(DateTime.Today, 70, null, null, null, null, null, file);

        Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectToActionResult>(result);
        Assert.Empty(db.BodyProgressEntries);
        Assert.True(controller.TempData.ContainsKey("Error"));
    }

    private static FormFile File(string content, string name, string contentType)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }
}
