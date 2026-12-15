using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public static class ProjectPathService
{
    // 実行時は絶対パス、DBS内では選択された保存形式を使う。
    public static void ResolvePaths(BoardProject project) => Visit(project, project.ProjectDirectory);

    private static void Visit(object value, string directory)
    {
        foreach (var property in value.GetType().GetProperties())
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0 ||
                property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always }) continue;
            var child = property.GetValue(value);
            if (child is string path && property.Name.EndsWith("Path", StringComparison.Ordinal))
                property.SetValue(value, Resolve(path, directory));
            else if (child is IDictionary<string, string> paths && property.Name.Contains("Paths", StringComparison.Ordinal))
            {
                foreach (var key in paths.Keys.ToList()) paths[key] = Resolve(paths[key], directory);
            }
            else if (child is IDictionary<string, BlinkStatePresentation> blinkPresentations)
            {
                foreach (var presentation in blinkPresentations.Values)
                    if (presentation is not null) Visit(presentation, directory);
            }
            else if (child is System.Collections.IEnumerable items && child is not string)
            {
                foreach (var item in items)
                    if (item is not null && item.GetType().Namespace == typeof(BoardProject).Namespace)
                        Visit(item, directory);
            }
        }
    }

    private static string Resolve(string path, string directory) => string.IsNullOrWhiteSpace(path)
        ? path : Path.GetFullPath(path, directory);

    public static void Relativize(JsonNode node, string directory, bool pathValues = false)
    {
        if (node is JsonObject obj)
            foreach (var pair in obj.ToList())
            {
                var isPath = pathValues || pair.Key.EndsWith("Path", StringComparison.Ordinal);
                if (isPath && pair.Value is JsonValue value && value.TryGetValue<string>(out var path) &&
                    !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path))
                    obj[pair.Key] = Path.GetRelativePath(directory, path);
                else if (pair.Value is { } child)
                    Relativize(child, directory, pair.Key.Contains("Paths", StringComparison.Ordinal));
            }
        else if (node is JsonArray array)
            foreach (var child in array)
                if (child is not null) Relativize(child, directory);
    }
}
