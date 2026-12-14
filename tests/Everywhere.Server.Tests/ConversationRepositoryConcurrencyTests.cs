using Everywhere.Server.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everywhere.Server.Tests;

public sealed class ConversationRepositoryConcurrencyTests
{
    [Test]
    public async Task AppendMessagesAsync_WhenCalledConcurrently_PreservesDistinctSequences()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"ew-conv-{Guid.NewGuid():N}.db");
        var services = new ServiceCollection();
        services.AddDbContext<ServerDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
        services.AddScoped<ConversationRepository>();
        await using var provider = services.BuildServiceProvider();

        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ServerDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        string conversationId;
        await using (var scope = provider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ConversationRepository>();
            conversationId = (await repo.EnsureConversationAsync(null, CancellationToken.None)).Id;
        }

        var tasks = Enumerable.Range(0, 8).Select(async i =>
        {
            await using var scope = provider.CreateAsyncScope();
            var repo = scope.ServiceProvider.GetRequiredService<ConversationRepository>();
            await repo.AppendMessagesAsync(
                conversationId,
                [($"user", $"m-{i}"), ("assistant", $"a-{i}")],
                CancellationToken.None);
        });

        await Task.WhenAll(tasks);

        await using (var scope = provider.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<ConversationRepository>();
            var messages = await repo.GetRecentMessagesAsync(conversationId, 100, CancellationToken.None);
            var sequences = messages.Select(static m => m.Sequence).ToList();
            Assert.That(sequences.Distinct().Count(), Is.EqualTo(sequences.Count));
        }

        File.Delete(dbPath);
    }
}