using System.Text.Json;
using System.IO;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static async Task SaveAsync(string path, BoardProject project) =>
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(project, Options));
    public static async Task<BoardProject> LoadAsync(string path) =>
        JsonSerializer.Deserialize<BoardProject>(await File.ReadAllTextAsync(path), Options)
        ?? throw new InvalidDataException("プロジェクトを読み込めませんでした。");
}
