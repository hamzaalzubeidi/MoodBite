using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MoodBite.Constants;
using MoodBite.Data;
using MoodBite.Models;
using MoodBite.Tests.TestSupport;

namespace MoodBite.Tests.Services;

public class SeederAndModelInvariantTests
{
    [Fact]
    public async Task Non_demo_seeding_is_idempotent_and_does_not_create_demo_users()
    {
        await using var provider = TestIdentity.CreateProvider();

        await DbSeeder.SeedAsync(provider, seedDemoData: false);
        var db = provider.GetRequiredService<ApplicationDbContext>();
        var first = Snapshot(db);

        await DbSeeder.SeedAsync(provider, seedDemoData: false);
        var second = Snapshot(db);

        Assert.Equal(first, second);
        Assert.Equal(ApplicationRoles.SeededRoles.OrderBy(role => role), db.Roles.Select(role => role.Name).OrderBy(role => role));
        Assert.Empty(db.Users);
        Assert.Equal(8, db.Diets.Count());
        Assert.Equal(6, db.Challenges.Count());
        Assert.True(db.Restaurants.Count() >= 40);
    }

    [Fact]
    public async Task Tenant_and_public_catalog_keys_are_unique_and_user_deletes_are_restricted()
    {
        await using var db = TestDb.CreateDb();

        AssertUniqueIndex(db, typeof(Diet), "Slug");
        AssertUniqueIndex(db, typeof(Clinic), "Slug");
        AssertUniqueIndex(db, typeof(ClinicMember), "ClinicId", "UserId");
        AssertUniqueIndex(db, typeof(ClinicPatient), "ClinicId", "PatientId");
        AssertUniqueIndex(db, typeof(ClinicInvitation), "TokenHash");

        var patientForeignKeys = db.Model.FindEntityType(typeof(ClinicPatient))!.GetForeignKeys();
        Assert.All(patientForeignKeys, foreignKey => Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior));
    }

    private static SeedSnapshot Snapshot(ApplicationDbContext db) =>
        new(
            db.Roles.Count(),
            db.Diets.Count(),
            db.Challenges.Count(),
            db.CommunityRecipes.Count(),
            db.Restaurants.Count(),
            db.Users.Count());

    private static void AssertUniqueIndex(ApplicationDbContext db, Type entityType, params string[] propertyNames)
    {
        var entity = db.Model.FindEntityType(entityType)!;
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique && index.Properties.Select(property => property.Name).SequenceEqual(propertyNames));
    }

    private sealed record SeedSnapshot(
        int Roles,
        int Diets,
        int Challenges,
        int CommunityRecipes,
        int Restaurants,
        int Users);
}
