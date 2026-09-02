using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoodBite.Constants;
using MoodBite.Data;
using MoodBite.Tests.TestSupport;

namespace MoodBite.Tests.Integration;

public class AuthorizationBoundaryTests : IClassFixture<MoodBiteWebApplicationFactory>
{
    private readonly MoodBiteWebApplicationFactory _factory;

    public AuthorizationBoundaryTests(MoodBiteWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task A_clinic_role_without_membership_cannot_open_a_patient_record()
    {
        var client = await _factory.CreateAuthenticatedClientAsync("other-dietitian-route", ApplicationRoles.Dietitian);
        var clinicId = await ClinicIdAsync("route-test-clinic");

        var response = await client.GetAsync($"/Clinic/Patients/Details/patient-route?clinicId={clinicId}");

        AssertBlockedByAuthorization(response);
    }

    [Fact]
    public async Task A_member_of_one_clinic_cannot_use_another_clinic_patient_id()
    {
        var client = await _factory.CreateAuthenticatedClientAsync("other-dietitian-route", ApplicationRoles.Dietitian);
        var otherClinicId = await ClinicIdAsync("other-route-test-clinic");

        var response = await client.GetAsync($"/Clinic/Patients/Details/patient-route?clinicId={otherClinicId}");

        AssertBlockedByAuthorization(response);
    }

    private async Task<int> ClinicIdAsync(string slug)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Clinics.Where(clinic => clinic.Slug == slug).Select(clinic => clinic.Id).SingleAsync();
    }

    private static void AssertBlockedByAuthorization(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            return;
        }

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("AccessDenied", response.Headers.Location?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }
}
