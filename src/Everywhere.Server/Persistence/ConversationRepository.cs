using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Everywhere.Server.Persistence;

public sealed class ConversationRepository(ServerDbContext db)
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ConversationLocks = new(StringComparer.Ordinal);

    public async Task<IReadOnlyList<ConversationEntity>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        return await db.Conversations
            .OrderByDescending(static c => c.UpdatedAtUtcTicks)
            .Take(limit)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<ConversationEntity?> GetAsync(string id, CancellationToken cancellationToken)
    {
        return await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<MessageEntity>> GetRecentMessagesAsync(
        string conversationId,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var recent = await db.Messages
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(static m => m.Sequence)
            .Take(limit)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        recent.Reverse();
        return recent;
    }

    public async Task<ConversationEntity> EnsureConversationAsync(string? conversationId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            var existing = await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }
        }

        var now = DateTimeOffset.UtcNow;
        var entity = new ConversationEntity
        {
            Id = string.IsNullOrWhiteSpace(conversationId) ? Guid.NewGuid().ToString("N") : conversationId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            CreatedAtUtcTicks = now.UtcTicks,
            UpdatedAtUtcTicks = now.UtcTicks,
            Title = "New conversation"
        };
        db.Conversations.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return entity;
    }

    public async Task AppendMessagesAsync(string conversationId, IEnumerable<(string Role, string Content)> messages, CancellationToken cancellationToken)
    {
        var gate = ConversationLocks.GetOrAdd(conversationId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var sequence = await db.Messages.Where(m => m.ConversationId == conversationId).MaxAsync(static m => (int?)m.Sequence, cancellationToken) ?? 0;
            var now = DateTimeOffset.UtcNow;
            foreach (var (role, content) in messages)
            {
                sequence++;
                db.Messages.Add(new MessageEntity
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ConversationId = conversationId,
                    Sequence = sequence,
                    Role = role,
                    Content = content,
                    CreatedAtUtc = now,
                    CreatedAtUtcTicks = now.UtcTicks
                });
            }

            var conversation = await db.Conversations.FirstAsync(c => c.Id == conversationId, cancellationToken);
            conversation.UpdatedAtUtc = now;
            conversation.UpdatedAtUtcTicks = now.UtcTicks;
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }
}