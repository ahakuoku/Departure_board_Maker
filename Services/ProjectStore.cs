using System.Text.Json;
using System.IO;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static string Serialize(BoardProject project) => JsonSerializer.Serialize(project, Options);
    public static BoardProject Deserialize(string json) => JsonSerializer.Deserialize<BoardProject>(json, Options)
        ?? throw new InvalidDataException("プロジェクトを読み込めませんでした。");
    public static BoardScene CloneScene(BoardScene scene)
    {
        var clone = JsonSerializer.Deserialize<BoardScene>(JsonSerializer.Serialize(scene, Options), Options)
            ?? throw new InvalidDataException("シーンを複製できませんでした。");
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name += " のコピー";
        return clone;
    }
    public static async Task SaveAsync(string path, BoardProject project) =>
        await File.WriteAllTextAsync(path, Serialize(project));
    public static async Task<BoardProject> LoadAsync(string path) =>
        Deserialize(await File.ReadAllTextAsync(path));
}
