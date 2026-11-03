using System.Text.Json;
using System.Text.RegularExpressions;
using Creoteca.Generation.Ingest;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;

namespace Creoteca.Generation.Stages;

public sealed record DirectionPalette(string Background, string Text, string Accent, List<string>? Extra = null);

public sealed record DirectionFonts(string Heading, string Body);

public sealed record DirectionDevice(string Id, string Purpose, string Step);

public sealed record StoryboardFrame(string StepId, string Frame, string Transition);

public sealed record CreativeDirection(
    string Metaphor,
    string Motif,
    string Mood,
    DirectionPalette Palette,
    DirectionFonts Fonts,
    string Motion,
    string Signature,
    List<DirectionDevice> Devices,
    List<StoryboardFrame> Storyboard);

public static partial class DeviceCatalog
{
    public static IReadOnlyDictionary<string, string> Parse(string body)
    {
        var headings = Heading().Matches(body).ToList();
        var sections = new Dictionary<string, string>();
        for (var i = 0; i < headings.Count; i++)
        {
            var end = i + 1 < headings.Count ? headings[i + 1].Index : body.Length;
            sections[headings[i].Groups[1].Value] = body[headings[i].Index..end].Trim();
        }
        return sections;
    }

    public static string Sections(string body, IEnumerable<string> ids)
    {
        var catalog = Parse(body);
        return string.Join("\n\n", ids.Distinct().Where(catalog.ContainsKey).Select(id => catalog[id]));
    }

    [GeneratedRegex(@"^### ([a-z0-9-]+)\s*$", RegexOptions.Multiline)]
    private static partial Regex Heading();
}

public sealed partial class DirectionStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "Direction";
    public const int MaxDevices = 4;
    const double MinTextContrast = 4.5;

    public static readonly string[] Fonts = ["Inter", "Manrope", "Golos Text", "Onest", "Montserrat", "PT Serif", "Unbounded", "Oswald", "Comfortaa", "Cormorant Garamond", "Playfair Display"];

    public async Task<StageResult<CreativeDirection>> RunAsync(SiteFacts facts, Brief brief, VideoScript script, string format, string sourceRunId, string model, PromptTemplate? prompt = null)
    {
        prompt ??= prompts.Latest("direction", "default");
        var devices = prompts.Latest("shared", "devices").Body;
        var catalog = DeviceCatalog.Parse(devices);
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["brief"] = JsonSerializer.Serialize(brief, PromptJson.Options),
                ["script"] = JsonSerializer.Serialize(script, PromptJson.Options),
                ["brand"] = facts.BrandName,
                ["palette"] = $"фон {facts.Colors.Background}, текст {facts.Colors.Text}, акцент {facts.Colors.Accent}",
                ["format"] = format,
                ["fonts"] = string.Join(", ", Fonts),
                ["devices"] = devices,
                ["maxDevices"] = MaxDevices.ToString(),
            },
            model,
            new { sourceRun = sourceRunId, format, script, brief, facts },
            prompts.Latest("shared", "fix"),
            Temperature: 0.9,
            Schema: Schemas.Load(prompt.SchemaOr("direction")));
        return await runner.RunAsync(call, reply => Check(reply, script, catalog));
    }

    static StageCheck<CreativeDirection> Check(string reply, VideoScript script, IReadOnlyDictionary<string, string> catalog)
    {
        var parsed = JsonReply.Parse<CreativeDirection>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var direction = parsed.Value!;
        var errors = new List<string>();
        foreach (var (field, value) in new[] { ("metaphor", direction.Metaphor), ("motif", direction.Motif), ("motion", direction.Motion), ("signature", direction.Signature) })
            if (string.IsNullOrWhiteSpace(value))
                errors.Add($"/{field}: must not be empty");

        if (direction.Palette is not { } palette || !Hex().IsMatch(palette.Background ?? "") || !Hex().IsMatch(palette.Text ?? "") || !Hex().IsMatch(palette.Accent ?? ""))
            errors.Add("/palette: background, text and accent must be colors like #1A2B3C");
        else if (QualityRules.Contrast(palette.Text, palette.Background) < MinTextContrast)
            errors.Add($"/palette/text: contrast with the background is {QualityRules.Contrast(palette.Text, palette.Background):0.0}:1, it must be at least {MinTextContrast}:1");

        if (!Fonts.Contains(direction.Fonts?.Heading))
            errors.Add($"/fonts/heading: \"{direction.Fonts?.Heading}\" is not available, choose from: {string.Join(", ", Fonts)}");
        if (!Fonts.Contains(direction.Fonts?.Body))
            errors.Add($"/fonts/body: \"{direction.Fonts?.Body}\" is not available, choose from: {string.Join(", ", Fonts)}");

        var steps = script.Steps.Select(s => s.Id).ToList();
        var devices = direction.Devices ?? [];
        if (devices.Count is 0 or > MaxDevices)
            errors.Add($"/devices: choose 1–{MaxDevices} devices that strengthen the message, got {devices.Count}");
        for (var i = 0; i < devices.Count; i++)
        {
            if (!catalog.ContainsKey(devices[i].Id ?? ""))
                errors.Add($"/devices/{i}/id: \"{devices[i].Id}\" is not in the catalog, use one of: {string.Join(", ", catalog.Keys)}");
            if (string.IsNullOrWhiteSpace(devices[i].Purpose))
                errors.Add($"/devices/{i}/purpose: explain which meaning this device strengthens, or remove it");
            if (!steps.Contains(devices[i].Step))
                errors.Add($"/devices/{i}/step: \"{devices[i].Step}\" is not a script step, use one of: {string.Join(", ", steps)}");
        }

        var storyboard = direction.Storyboard ?? [];
        if (!storyboard.Select(f => f.StepId).SequenceEqual(steps))
            errors.Add($"/storyboard: must have one frame per script step in order: {string.Join(", ", steps)}");
        for (var i = 0; i < storyboard.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(storyboard[i].Frame))
                errors.Add($"/storyboard/{i}/frame: describe what is in the frame");
            if (string.IsNullOrWhiteSpace(storyboard[i].Transition))
                errors.Add($"/storyboard/{i}/transition: describe how this frame turns into the next one");
        }
        return new(direction, errors);
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Hex();
}
