#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Runs ApplicationUserStore.UpdateAsync against SQLite, where a trigger can make the database itself reject
// the account update, and reads the account back through a fresh context to see what was stored.
public sealed class ApplicationUserStoreTests : IDisposable
{
    private const string UserId = "application-user-store-user";
    private const string Email = "application-user-store-user@example.com";
    private const string OriginalPhoneNumber = "555-0100";
    private const string ChangedPhoneNumber = "555-0199";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ApplicationUserStoreTests()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
        context.Users.Add(new ApplicationUser
        {
            Id = UserId,
            UserName = Email,
            NormalizedUserName = Email.ToUpperInvariant(),
            Email = Email,
            PhoneNumber = OriginalPhoneNumber,
            SecurityStamp = Guid.NewGuid().ToString(),
            ConcurrencyStamp = Guid.NewGuid().ToString()
        });
        context.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task RejectedAccountUpdateReturnsWriteRejectedInsteadOfThrowing()
    {
        await RejectAccountUpdatesInDatabaseAsync();

        var result = await UpdatePhoneNumberAsync();

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Equal("WriteRejected", error.Code);
    }

    [Fact]
    public async Task RejectedAccountUpdateErrorCarriesNoDatabaseText()
    {
        await RejectAccountUpdatesInDatabaseAsync();

        var result = await UpdatePhoneNumberAsync();

        var error = Assert.Single(result.Errors);
        Assert.DoesNotContain("write rejected", error.Description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AspNetUsers", error.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectedAccountUpdateLeavesStoredAccountUnchanged()
    {
        await RejectAccountUpdatesInDatabaseAsync();

        await UpdatePhoneNumberAsync();

        Assert.Equal(OriginalPhoneNumber, await ReadStoredPhoneNumberAsync());
    }

    [Fact]
    public async Task ConcurrentAccountEditStillReturnsConcurrencyFailure()
    {
        using var context = CreateContext();
        using var store = new ApplicationUserStore(context);
        var user = await store.FindByIdAsync(UserId);
        Assert.NotNull(user);
        user.PhoneNumber = ChangedPhoneNumber;

        using (var otherRequestContext = CreateContext())
        {
            await otherRequestContext.Database.ExecuteSqlRawAsync(
                "UPDATE AspNetUsers SET ConcurrencyStamp = {0} WHERE Id = {1}", Guid.NewGuid().ToString(), UserId);
        }

        var result = await store.UpdateAsync(user);

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Equal(new IdentityErrorDescriber().ConcurrencyFailure().Code, error.Code);
        Assert.NotEqual("WriteRejected", error.Code);
    }

    [Fact]
    public async Task AcceptedAccountUpdateSucceedsAndIsStored()
    {
        var result = await UpdatePhoneNumberAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(ChangedPhoneNumber, await ReadStoredPhoneNumberAsync());
    }

    private async Task<IdentityResult> UpdatePhoneNumberAsync()
    {
        using var context = CreateContext();
        using var store = new ApplicationUserStore(context);
        var user = await store.FindByIdAsync(UserId);
        Assert.NotNull(user);
        user.PhoneNumber = ChangedPhoneNumber;
        return await store.UpdateAsync(user);
    }

    private async Task<string?> ReadStoredPhoneNumberAsync()
    {
        using var readContext = CreateContext();
        var stored = await readContext.Users.AsNoTracking().SingleAsync(candidate => candidate.Id == UserId);
        return stored.PhoneNumber;
    }

    // Makes SQLite itself abort any update to an account row, a non-concurrency rejection such as a
    // read-only database produces. Added after seeding so the seed itself still succeeds.
    private async Task RejectAccountUpdatesInDatabaseAsync()
    {
        using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectApplicationUserStoreUpdate BEFORE UPDATE ON AspNetUsers BEGIN SELECT RAISE(ABORT, 'write rejected'); END;");
    }

    private AppIdentityDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseSqlite(_connection)
            .Options);
}
