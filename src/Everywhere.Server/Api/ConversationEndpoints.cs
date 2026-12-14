using Everywhere.Server.Persistence;

namespace Everywhere.Server.Api;

public static class ConversationEndpoints
{
    public static void MapConversationEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/conversations").RequireAuthorization();
        group.MapGet("/", ListConversations);
        group.MapGet("/{id}", GetConversation);
    }

    private static async Task<IResult> ListConversations(ConversationRepository repository, CancellationToken cancellationToken)
    {
        var items = await repository.ListAsync(100, cancellationToken);
        return Results.Json(items.Select(static c => new
        {
            c.Id,
            c.Title,
            c.CreatedAtUtc,
            c.UpdatedAtUtc
        }));
    }

    private static async Task<IResult> GetConversation(string id, ConversationRepository repository, CancellationToken cancellationToken)
    {
        var conversation = await repository.GetAsync(id, cancellationToken);
        if (conversation is null)
        {
            return Results.NotFound();
        }

        var messages = await repository.GetRecentMessagesAsync(id, 500, cancellationToken);
        return Results.Json(new
        {
            conversation.Id,
            conversation.Title,
            conversation.CreatedAtUtc,
            conversation.UpdatedAtUtc,
            messages = messages.Select(static m => new { m.Id, m.Role, m.Content, m.Sequence, m.CreatedAtUtc })
        });
    }
}