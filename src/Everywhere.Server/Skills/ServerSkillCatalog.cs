using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Everywhere.Common.Frontmatter;
using Everywhere.Server.Configuration;
namespace Everywhere.Server.Skills;

/// <summary>
/// Loads SKILL.md files from optional roots using the shared frontmatter parser from Everywhere.Core.
/// </summary>
public sealed partial class ServerSkillCatalog
{
    private readonly ServerSettings _settings;
    private readonly ConcurrentDictionary<string, SkillEntry> _skills = new(StringComparer.OrdinalIgnoreCase);

    public ServerSkillCatalog(ServerSettings settings)
    {
        _settings = settings;
    }

    public void Reload()
    {
        _skills.Clear();
        foreach (var root in EnumerateSkillRoots())
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(root, "SKILL.md", SearchOption.AllDirectories))
            {
                TryLoadSkill(file);
            }
        }
    }

    public string BuildPromptSection()
    {
        if (_skills.IsEmpty)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder();
        builder.AppendLine("## Available skills");
        foreach (var skill in _skills.Values.OrderBy(static s => s.Id, StringComparer.OrdinalIgnoreCase))
        {
            builder.AppendLine($"- **{skill.Name}** ({skill.Id}): {skill.Description}");
        }

        builder.AppendLine();
        builder.AppendLine("When a skill applies, call `read_skill_instructions` with its id to load the full SKILL.md body.");
        return builder.ToString();
    }

    public string GetSkillBody(string skillId)
    {
        if (_skills.TryGetValue(skillId, out var skill))
        {
            return skill.Body;
        }

        throw new KeyNotFoundException($"Skill '{skillId}' was not found.");
    }

    public IReadOnlyCollection<SkillEntry> List() => _skills.Values.OrderBy(static s => s.Id).ToList();

    private IEnumerable<string> EnumerateSkillRoots()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "Assets", "Skills");
        foreach (var configured in _settings.SkillRoots)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                yield return configured;
            }
        }
    }

    private void TryLoadSkill(string path)
    {
        try
        {
            var content = File.ReadAllText(path);
            var (_, body, rawFrontmatter, _, _) = MarkdownFrontmatterParser.Parse(content);
            string? name = null;
            string? description = null;
            if (rawFrontmatter is not null)
            {
                var mapping = YamlFrontmatterParser.ParseMapping(rawFrontmatter);
                if (mapping.Values is { } values)
                {
                    var diagnostics = new List<FrontmatterDiagnostic>();
                    name = YamlValueReader.ReadString(values, "name", diagnostics);
                    description = YamlValueReader.ReadString(values, "description", diagnostics);
                }
            }

            var folderName = new DirectoryInfo(Path.GetDirectoryName(path) ?? string.Empty).Name;
            name ??= folderName;
            description ??= FindFirstMeaningfulParagraph(body) ?? $"Skill at {path}";
            var id = folderName;
            _skills[id] = new SkillEntry(id, name, description, body);
        }
        catch
        {
            // Skip malformed skill files.
        }
    }

    private static string? FindFirstMeaningfulParagraph(string body)
    {
        foreach (var paragraph in body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = paragraph.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            return WhitespaceCollapse().Replace(trimmed, " ");
        }

        return null;
    }

    [GeneratedRegex("\\s+")]
    private static partial Regex WhitespaceCollapse();
}

public sealed record SkillEntry(string Id, string Name, string Description, string Body);