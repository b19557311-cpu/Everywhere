using Everywhere.Server.Configuration;

namespace Everywhere.Server.Api;

/// <summary>
/// Exposes which model identifiers the server can run.
/// </summary>
public static class ModelCatalog
{
    public static bool TryResolveRequestedModel(ServerSettings settings, string? requestedModel, out string resolvedModel, out string? error)
    {
        error = null;
        var allowed = GetAllowedModelIds(settings);
        if (string.IsNullOrWhiteSpace(requestedModel))
        {
            resolvedModel = settings.Provider.ModelId ?? allowed.First();
            return true;
        }

        if (!allowed.Contains(requestedModel, StringComparer.Ordinal))
        {
            resolvedModel = requestedModel;
            error = $"Model '{requestedModel}' is not configured on this server.";
            return false;
        }

        resolvedModel = requestedModel;
        return true;
    }

    public static HashSet<string> GetAllowedModelIds(ServerSettings settings)
    {
        var models = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(settings.Provider.ModelId))
        {
            models.Add(settings.Provider.ModelId);
        }

        foreach (var model in settings.Provider.AdditionalModelIds)
        {
            if (!string.IsNullOrWhiteSpace(model))
            {
                models.Add(model);
            }
        }

        if (models.Count == 0)
        {
            models.Add("everywhere-server");
        }

        return models;
    }
}