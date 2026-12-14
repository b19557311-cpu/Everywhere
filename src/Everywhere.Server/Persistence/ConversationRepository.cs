using Microsoft.EntityFrameworkCore;

namespace Everywhere.Server.Persistence;

public sealed class ConversationRepository(ServerDbContext db)
{
    public async Task<IReadOnlyList<ConversationEntity>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        return await db.Conversations
            .OrderByDescending(static c => c.UpdatedAtUtc)
            .Take(limit)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<ConversationEntity?> GetAsync(string id, CancellationToken cancellationToken)
    {
        return await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<MessageEntity>> GetMessagesAsync(string conversationId, CancellationToken cancellationToken)
    {
        return await db.Messages
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(static m => m.Sequence)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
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
            Title = "New conversation"
        };
        db.Conversations.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return entity;
    }

    public async Task AppendMessagesAsync(string conversationId, IEnumerable<(string Role, string Content)> messages, CancellationToken cancellationToken)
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
                CreatedAtUtc = now
            });
        }

        var conversation = await db.Conversations.FirstAsync(c => c.Id == conversationId, cancellationToken);
        conversation.UpdatedAtUtc = now;
        await db.SaveChangesAsync(cancellationToken);
    }
}