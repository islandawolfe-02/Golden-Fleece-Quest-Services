using System.Text.Json;

namespace Academy.Shared;

/// <summary>One set of JSON options for every service.</summary>
public static class JsonOptions
{
    /// <summary>Web defaults: camelCase names, so every GameState field round-trips.</summary>
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
}
