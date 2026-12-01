using System.Text;

namespace Creoteca.Generation.Stages;

public sealed record PlacedSlot(FormatSlot Slot, BriefArgument? Argument, string? Line);

public sealed record FormatTimeline(string Format, string? Unfit, bool Fits15, bool Fits30, List<PlacedSlot> Slots, List<string> Missing15, List<string> Missing30, double Seconds15 = 0, string? Slow = null)
{
    public List<PlacedSlot> SlotsFor(int duration) =>
        [.. Slots.Where(s => s.Line is not null && (duration > AdFormats.ShortSeconds || !s.Slot.Only30))];
}

public static class Timeline
{
    public static FormatTimeline Build(Brief brief, AdFormat format, string? hook = null)
    {
        if (Unfit(brief, format) is { } reason)
            return new(format.Id, reason, false, false, [], [], []);

        hook ??= brief.Avatar?.Hooks?.FirstOrDefault() ?? "хук";
        var offer = brief.MainOffer?.Line ?? brief.MainOffer?.Text;
        var offerNumbers = Verbatim.Numbers(offer ?? "").ToHashSet();
        var ranked = (brief.Arguments ?? [])
            .Select((a, i) => (Argument: a, Index: i))
            .Where(x => Verbatim.Numbers(x.Argument.Line) is not { Count: > 0 } numbers || !numbers.All(offerNumbers.Contains))
            .Where(x => !Repeats(hook, x.Argument.Line))
            .OrderBy(x => x.Argument.Level)
            .ThenBy(x => x.Argument.Line.Any(char.IsDigit) ? 0 : 1)
            .ThenBy(x => x.Index)
            .Select(x => x.Argument)
            .ToList();

        var slots = format.Slots;
        var holder = new int?[ranked.Count];
        var held = new int?[slots.Count];
        bool Fits(int slot, int argument) => slots[slot].Takes?.Contains(ranked[argument].Kind) == true;

        bool Place(int slot, bool[] seen)
        {
            for (var a = 0; a < ranked.Count; a++)
            {
                if (seen[a] || !Fits(slot, a))
                    continue;
                seen[a] = true;
                if (holder[a] is { } other && !Place(other, seen))
                    continue;
                holder[a] = slot;
                held[slot] = a;
                return true;
            }
            return false;
        }

        var bodies = Enumerable.Range(0, slots.Count).Where(i => slots[i].Role == "body").ToList();
        foreach (var phase in new Func<FormatSlot, bool>[] { s => !s.Only30 && !s.Optional, s => s.Only30 && !s.Optional, s => s.Optional })
            foreach (var slot in bodies.Where(i => phase(slots[i])))
                Place(slot, new bool[ranked.Count]);

        var order = bodies.OrderBy(i => slots[i].Only30 ? 1 : 0).ThenBy(i => i).ToList();
        for (var changed = true; changed;)
        {
            changed = false;
            for (var x = 0; x < order.Count; x++)
                for (var y = x + 1; y < order.Count; y++)
                    if (held[order[x]] is { } early && held[order[y]] is { } late && late < early && Fits(order[x], late) && Fits(order[y], early))
                    {
                        (held[order[x]], held[order[y]]) = (late, early);
                        changed = true;
                    }
        }

        var shortBodies = bodies.Where(i => !slots[i].Only30).ToList();
        double Seconds() => Math.Max(Tempo.PreferredHook, Read(hook)) + shortBodies.Sum(i => held[i] is { } a ? Read(ranked[a].Line) : 0) + Math.Max(Tempo.FinaleHold, Read(offer));
        while (Seconds() > AdFormats.ShortSeconds + Tolerance && Shorter())
        {
        }

        bool Shorter()
        {
            foreach (var slot in shortBodies.Where(i => held[i] is not null).OrderByDescending(i => Read(ranked[held[i]!.Value].Line)))
            {
                var current = held[slot]!.Value;
                for (var a = 0; a < ranked.Count; a++)
                {
                    if (!Fits(slot, a) || Read(ranked[a].Line) >= Read(ranked[current].Line))
                        continue;
                    var owner = Enumerable.Range(0, slots.Count).Cast<int?>().FirstOrDefault(i => held[i!.Value] == a);
                    if (owner is null)
                        held[slot] = a;
                    else if (slots[owner.Value].Only30 && Fits(owner.Value, current))
                        (held[slot], held[owner.Value]) = (a, current);
                    else
                        continue;
                    return true;
                }
            }
            return false;
        }

        var placed = slots.Select((s, i) => s.Role switch
        {
            "hook" => new PlacedSlot(s, null, hook),
            "offer" => new PlacedSlot(s, null, offer ?? "оффер"),
            _ => held[i] is { } a ? new PlacedSlot(s, ranked[a], ranked[a].Line) : new PlacedSlot(s, null, null),
        }).ToList();
        var missing15 = placed.Where(p => p.Slot.Role == "body" && !p.Slot.Only30 && !p.Slot.Optional && p.Argument is null).Select(p => p.Slot.What!).ToList();
        var missing30 = placed.Where(p => p.Slot.Role == "body" && !p.Slot.Optional && p.Argument is null).Select(p => p.Slot.What!).ToList();
        var seconds = Math.Round(Seconds(), 1);
        var slow = seconds > AdFormats.ShortSeconds + Tolerance ? $"строки читаются {seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} с, а версия длится {AdFormats.ShortSeconds} с" : null;
        return new(format.Id, null, missing15.Count == 0 && slow is null, missing30.Count == 0 && slow is null, placed, missing15, missing30, seconds, slow);
    }

    const double Tolerance = 0.05;
    const double Overlap = 0.6;
    const int MinShared = 2;

    public static bool Repeats(string hook, string line)
    {
        var said = Stems(hook);
        var own = Stems(line);
        var shared = own.Count(said.Contains);
        return shared >= MinShared && shared >= Overlap * own.Count;
    }

    static List<string> Stems(string text) =>
        [.. System.Text.RegularExpressions.Regex.Matches(text.ToLowerInvariant().Replace('ё', 'е'), @"\p{L}{4,}").Select(m => m.Value[..4]).Distinct()];

    public static double Read(string? line) => line is null ? 0
        : Math.Max(TextGuide.MinSeconds, QualityRules.Words(line) / TextGuide.WordsPerSecond) + Tempo.TextMove / 2 + Tempo.TextFade;

    static string? Unfit(Brief brief, AdFormat format)
    {
        var reasons = new List<string>();
        if (format.Requires.Contains(Directing.Price) && brief.OfferPrice is null)
            reasons.Add("у оффера нет цены");
        if (format.Requires.Contains(AdFormats.Situation) && brief.Avatar?.HookStyle != AdFormats.Situation)
            reasons.Add("сайт не называет проблему клиента");
        return reasons.Count == 0 ? null : string.Join(", ", reasons);
    }

    public static List<PlacedSlot> Numbered(FormatTimeline timeline) =>
        timeline.SlotsFor(timeline.Fits30 ? 2 * AdFormats.ShortSeconds : AdFormats.ShortSeconds);

    public static List<FormatTimeline> BuildAll(Brief brief, IEnumerable<AdFormat> formats) => [.. formats.Select(f => Build(brief, f))];

    public static string Report(Brief brief, IReadOnlyList<FormatTimeline> timelines)
    {
        var text = new StringBuilder($"Доводов: {brief.Arguments?.Count ?? 0}.\n");
        foreach (var t in timelines)
        {
            if (t.Unfit is not null)
                text.AppendLine($"{t.Format}: не подходит — {t.Unfit}");
            else if (!t.Fits15)
                text.AppendLine($"{t.Format}: 15 с не собрать — {(t.Missing15.Count > 0 ? $"нет доводов для {Quoted(t.Missing15)}" : t.Slow)}");
            else
            {
                text.AppendLine($"{t.Format} 15 с ({t.Seconds15.ToString(System.Globalization.CultureInfo.InvariantCulture)} с чтения): {Chain(t.SlotsFor(AdFormats.ShortSeconds))}");
                text.AppendLine(t.Fits30
                    ? $"{t.Format} 30 с: {Chain(t.SlotsFor(2 * AdFormats.ShortSeconds))}"
                    : $"{t.Format}: 30 с не собрать — нет доводов для {Quoted(t.Missing30.Except(t.Missing15).ToList())}");
            }
        }
        var short15 = timelines.Where(t => t.Fits15).Select(t => t.Format).ToList();
        var long30 = timelines.Where(t => t.Fits30).Select(t => t.Format).ToList();
        text.Append($"Итог: 15 с — {(short15.Count > 0 ? string.Join(", ", short15) : "ни один формат")}; 30 с — {(long30.Count > 0 ? string.Join(", ", long30) : "ни один формат")}.");
        return text.ToString();
    }

    static string Chain(IEnumerable<PlacedSlot> slots) =>
        string.Join(" → ", slots.Select(s => s.Slot.Role switch { "hook" => $"хук «{s.Line}»", "offer" => $"оффер «{s.Line}»", _ => $"«{s.Line}»" }));

    static string Quoted(IEnumerable<string> whats) => string.Join(", ", whats.Select(w => $"«{w}»"));
}
