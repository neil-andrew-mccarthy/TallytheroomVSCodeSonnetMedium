using System.Text.Json;

namespace TallyTheRoom.Core;

public record Hero(string? ImageUrl, string? Headline, string? Subheadline);

/// <param name="Type">description, agenda, trainer, location or faq.</param>
public record Block(string Type, string? Title, string? Text);

/// <param name="Type">text, dropdown or checkbox.</param>
public record Question(string Id, string Label, string Type, List<string>? Options, bool Required, bool InHouseInterest);

public record FieldSetting(bool Enabled, bool Required);

public record FormConfig(Dictionary<string, FieldSetting> Fields, List<Question> Questions)
{
    /// <summary>Predefined fields. Email and GDPR consent are always required, so they are not listed as options.</summary>
    public static readonly (string Key, string Label)[] Predefined =
    [
        ("firstName", "First name"), ("lastName", "Last name"), ("phone", "Phone"),
        ("jobTitle", "Job title"), ("company", "Company"), ("dietaryNeeds", "Dietary needs"),
    ];

    public static FormConfig Default => new(
        new() { ["firstName"] = new(true, true), ["lastName"] = new(true, true), ["company"] = new(true, false) }, []);
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string json, T fallback) => JsonSerializer.Deserialize<T>(json, Options) ?? fallback;

    public static FormConfig Form(string json)
    {
        var form = JsonSerializer.Deserialize<FormConfig>(json, Options);
        return form is { Fields: not null, Questions: not null } ? form : FormConfig.Default;
    }

    public static Dictionary<string, string> Answers(string json) => Read(json, new Dictionary<string, string>());
}
