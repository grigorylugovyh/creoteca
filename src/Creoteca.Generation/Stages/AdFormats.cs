using System.Text;
using System.Text.Json;

namespace Creoteca.Generation.Stages;

public sealed record FormatSlot(string Role, string? What = null, List<string>? Takes = null, bool Only30 = false, bool Optional = false);

public sealed record AdFormat(string Id, string Name, string What, string When, string WhenNot, string HookScene, string Hero, string Photo, List<string> Requires, List<FormatSlot> Slots)
{
    public List<FormatSlot> SlotsFor(int duration) => [.. Slots.Where(s => duration > AdFormats.ShortSeconds || !s.Only30)];
}

public static class AdFormats
{
    public const int ShortSeconds = 15;
    public const int MinLongSlots = 3;
    public const string Situation = "situation";

    public static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>
    {
        ["result"] = "что получит зритель",
        ["ease"] = "как быстро и легко",
        ["trust"] = "надёжность компании: опыт, лицензия, клиенты, гарантия",
        ["how"] = "как это работает: шаг процесса или действие продукта",
        ["product"] = "что входит: состав, комплект, ассортимент",
        ["review"] = "отзыв или оценка клиента с сайта",
        ["price"] = "цена, скидка или условие оплаты",
    };

    static readonly string[] Flags = [Directing.Price, Situation];

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    sealed record Description(string? Name, string? What, string? When, string? WhenNot, string? HookScene, string? Hero, string? Photo, List<string>? Requires, List<FormatSlot>? Slots);

    static readonly Lazy<IReadOnlyList<AdFormat>> DefaultValue = new(() => Load(Path.Combine(AppContext.BaseDirectory, "dictionaries", "formats")));

    public static IReadOnlyList<AdFormat> Default => DefaultValue.Value;

    public static IReadOnlyList<AdFormat> Load(string directory)
    {
        var formats = new List<AdFormat>();
        foreach (var file in Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal))
        {
            Description d;
            try
            {
                d = JsonSerializer.Deserialize<Description>(File.ReadAllText(file), Json) ?? throw new JsonException("empty");
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"{file}: {e.Message}");
            }
            var problems = new List<string>();
            foreach (var (field, value) in new[] { ("name", d.Name), ("what", d.What), ("when", d.When), ("whenNot", d.WhenNot), ("hookScene", d.HookScene), ("hero", d.Hero), ("photo", d.Photo) })
                if (string.IsNullOrWhiteSpace(value))
                    problems.Add($"{field} is empty");
            foreach (var flag in (d.Requires ?? []).Where(f => !Flags.Contains(f)))
                problems.Add($"requires \"{flag}\" is not one of: {string.Join(", ", Flags)}");
            var slots = d.Slots ?? [];
            if (slots.Count(s => s.Role == "hook") != 1 || slots.FirstOrDefault()?.Role != "hook")
                problems.Add("the first slot and only it is the hook");
            if (slots.Count(s => s.Role == "offer") != 1 || slots.LastOrDefault()?.Role != "offer")
                problems.Add("the last slot is the one offer");
            for (var i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot.Role is not ("hook" or "body" or "offer"))
                    problems.Add($"slots[{i}]: role \"{slot.Role}\" is not hook, body or offer");
                if (slot.Role != "body" && (slot.Only30 || slot.Optional))
                    problems.Add($"slots[{i}]: the {slot.Role} is in both versions and is never optional");
                if (slot.Role == "body" && (string.IsNullOrWhiteSpace(slot.What) || slot.Takes is not { Count: > 0 }))
                    problems.Add($"slots[{i}]: a body slot needs what and takes");
                foreach (var kind in (slot.Takes ?? []).Where(k => !Kinds.ContainsKey(k)))
                    problems.Add($"slots[{i}]: kind \"{kind}\" is not one of: {string.Join(", ", Kinds.Keys)}");
            }
            if (!slots.Any(s => s.Role == "body" && !s.Only30 && !s.Optional))
                problems.Add("the 15 s version needs at least one required body slot");
            if (slots.Count(s => s.Only30 && !s.Optional) < MinLongSlots)
                problems.Add($"the 30 s version needs at least {MinLongSlots} required only30 slots, so its extra {ShortSeconds} s are read at the pace of the rest");
            if (problems.Count > 0)
                throw new InvalidDataException($"{file}: {string.Join("; ", problems)}");
            formats.Add(new(Path.GetFileNameWithoutExtension(file), d.Name!, d.What!, d.When!, d.WhenNot!, d.HookScene!, d.Hero!, d.Photo!, d.Requires ?? [], slots));
        }
        return formats;
    }

    public static string Catalog(IEnumerable<AdFormat> formats, IEnumerable<string>? ids = null)
    {
        var chosen = ids is null ? formats : formats.Where(f => ids.Contains(f.Id));
        return string.Join("\n\n", chosen.Select(f => new StringBuilder()
            .AppendLine($"### {f.Id}")
            .AppendLine($"Что это: {f.What}.")
            .AppendLine($"Когда: {f.When}.")
            .AppendLine($"Когда нет: {f.WhenNot}.")
            .AppendLine($"Сцена-хук: {f.HookScene}.")
            .AppendLine($"Скелет 15 с: {Skeleton(f.SlotsFor(ShortSeconds))}.")
            .AppendLine($"Скелет 30 с: {Skeleton(f.SlotsFor(2 * ShortSeconds))}.")
            .AppendLine($"Главный предмет: {f.Hero}.")
            .Append($"Реальное фото: {f.Photo}.")
            .ToString()));
    }

    static string Skeleton(IEnumerable<FormatSlot> slots) =>
        string.Join(" · ", slots.Select(s => s.Role switch { "hook" => "хук", "offer" => "оффер и бренд", _ => s.What + (s.Optional ? " (если есть)" : "") }));
}
