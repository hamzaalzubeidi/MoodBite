using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using MoodBite.Areas.Clinic.Controllers;
using MoodBite.Constants;
using MoodBite.Controllers;
using MoodBite.ViewModels.Account;
using MoodBite.ViewModels.Clinic;

namespace MoodBite.Tests.Security;

public class ControllerSecurityMetadataTests
{
    private static readonly Assembly ApplicationAssembly = typeof(HomeController).Assembly;

    [Fact]
    public void Every_admin_controller_is_restricted_to_the_admin_role()
    {
        var controllers = ApplicationAssembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsPublic: true } &&
                           type.Namespace == "MoodBite.Areas.Admin.Controllers" &&
                           typeof(ControllerBase).IsAssignableFrom(type))
            .ToArray();

        Assert.NotEmpty(controllers);
        foreach (var controller in controllers)
        {
            var authorization = Assert.Single(controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true));
            Assert.Equal(ApplicationRoles.Admin, authorization.Roles);
        }
    }

    [Fact]
    public void Clinic_controllers_require_clinic_roles_except_the_invitation_entry_point()
    {
        var clinicControllers = ApplicationAssembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsPublic: true } &&
                           type.Namespace == "MoodBite.Areas.Clinic.Controllers" &&
                           type != typeof(PatientsController) &&
                           typeof(ControllerBase).IsAssignableFrom(type))
            .ToArray();

        Assert.NotEmpty(clinicControllers);
        foreach (var controller in clinicControllers)
        {
            var authorization = Assert.Single(controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true));
            Assert.Equal(ApplicationRoles.ClinicAreaAccess, authorization.Roles);
        }

        AssertClinicAuthorization(nameof(PatientsController.Index));
        AssertClinicAuthorization(nameof(PatientsController.Details));
        AssertClinicAuthorization(nameof(PatientsController.LinkExisting));
        AssertClinicAuthorization(nameof(PatientsController.Invite));

        var accept = RequiredMethod(
            typeof(PatientsController),
            nameof(PatientsController.Accept),
            typeof(string),
            typeof(CancellationToken));
        Assert.NotNull(accept.GetCustomAttribute<AllowAnonymousAttribute>());

        var acceptInvitation = RequiredMethod(
            typeof(PatientsController),
            nameof(PatientsController.AcceptInvitation),
            typeof(string),
            typeof(CancellationToken));
        var authenticated = Assert.Single(acceptInvitation.GetCustomAttributes<AuthorizeAttribute>());
        Assert.Null(authenticated.Roles);
    }

    [Fact]
    public void Every_declared_unsafe_http_action_validates_an_antiforgery_token()
    {
        var unsafeActions = ApplicationAssembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type))
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttributes<HttpMethodAttribute>(inherit: true)
                .SelectMany(attribute => attribute.HttpMethods)
                .Any(httpMethod => !IsSafeHttpMethod(httpMethod)))
            .ToArray();

        Assert.NotEmpty(unsafeActions);
        foreach (var action in unsafeActions)
        {
            var validatesToken = action.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), inherit: true) ||
                                 action.DeclaringType!.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), inherit: true) ||
                                 action.IsDefined(typeof(AutoValidateAntiforgeryTokenAttribute), inherit: true) ||
                                 action.DeclaringType.IsDefined(typeof(AutoValidateAntiforgeryTokenAttribute), inherit: true);

            Assert.True(validatesToken, $"{action.DeclaringType!.FullName}.{action.Name} accepts an unsafe HTTP verb without antiforgery validation.");
        }
    }

    [Fact]
    public void Abuse_prone_endpoints_keep_their_named_rate_limit_policies()
    {
        AssertRateLimit(typeof(ScannerController), "scanner");
        AssertRateLimit(typeof(ChatController), "ai");

        AssertRateLimit(RequiredMethod(typeof(AccountController), nameof(AccountController.Login), typeof(LoginViewModel)), "auth");
        AssertRateLimit(RequiredMethod(typeof(AccountController), nameof(AccountController.Register), typeof(RegisterViewModel)), "auth");
        AssertRateLimit(RequiredMethod(typeof(AccountController), nameof(AccountController.ForgotPassword), typeof(ForgotPasswordViewModel)), "auth");
        AssertRateLimit(RequiredMethod(typeof(PatientsController), nameof(PatientsController.Invite), typeof(ClinicInvitePatientViewModel), typeof(CancellationToken)), "auth");
        AssertRateLimit(RequiredMethod(typeof(PatientsController), nameof(PatientsController.Accept), typeof(string), typeof(CancellationToken)), "auth");
        AssertRateLimit(RequiredMethod(typeof(PatientsController), nameof(PatientsController.AcceptInvitation), typeof(string), typeof(CancellationToken)), "auth");
    }

    private static void AssertClinicAuthorization(string methodName)
    {
        var method = typeof(PatientsController).GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(candidate => candidate.Name == methodName);
        var authorization = Assert.Single(method.GetCustomAttributes<AuthorizeAttribute>());
        Assert.Equal(ApplicationRoles.ClinicAreaAccess, authorization.Roles);
    }

    private static void AssertRateLimit(MemberInfo member, string expectedPolicy)
    {
        var rateLimit = Assert.Single(member.GetCustomAttributes<EnableRateLimitingAttribute>(inherit: true));
        Assert.Equal(expectedPolicy, rateLimit.PolicyName);
    }

    private static MethodInfo RequiredMethod(Type type, string name, params Type[] parameterTypes) =>
        type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public, parameterTypes)
        ?? throw new InvalidOperationException($"Could not find {type.FullName}.{name}.");

    private static bool IsSafeHttpMethod(string method) =>
        method.Equals("GET", StringComparison.OrdinalIgnoreCase) ||
        method.Equals("HEAD", StringComparison.OrdinalIgnoreCase) ||
        method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase) ||
        method.Equals("TRACE", StringComparison.OrdinalIgnoreCase);
}
