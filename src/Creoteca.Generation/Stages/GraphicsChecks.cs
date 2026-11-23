using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Creoteca.Render.Security;
using Creoteca.Render.Validation;

namespace Creoteca.Generation.Stages;

public sealed record DrawnGraphic(string Svg, JsonElement Values, string? Code = null);

public sealed record GraphicsCheck(Dictionary<string, DrawnGraphic> Graphics, List<string> Errors, List<string> Notes);

public static partial class GraphicsChecks
{
    static readonly string[] Colors = ["fill", "stroke"];
    static readonly string[] Numbers = ["x", "y", "rotation", "scale", "opacity"];
    const string Morph = "morph";

    public static IReadOnlyList<HardRule> Rules =>
    [
        new("graphics.set", "нарисована каждая графика из graphics плана, под тем же ключом, и никакой другой"),
        new("graphics.svg", "svg — один документ <svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"…\"> только из элементов рисования: svg, g, defs, path, rect, circle, ellipse, line, polyline, polygon, linearGradient, radialGradient, stop, clipPath, mask, use; без style, class, script, image и внешних ссылок"),
        new("graphics.text", "в svg нет текста (text, tspan, textPath): надписи ролика — отдельные элементы плана"),
        new("graphics.states", "values — ровно состояния графики из плана; каждое состояние задаёт одни и те же части и одни и те же свойства, чтобы предмет выглядел одинаково, откуда бы он ни пришёл в это состояние"),
        new("graphics.parts", "каждая часть в values — data-part хотя бы одного элемента svg; имя части — латиница, цифры, - и _"),
        new("graphics.props", $"свойства части: {string.Join(", ", Colors)} — цвет; {string.Join(", ", Numbers)} — число, opacity от 0 до 1, scale больше 0, x и y в единицах viewBox, rotation в градусах; {Morph} — данные пути d, только у частей-path"),
        new("graphics.code", "code необязателен: тело функции (svg, tl, ctx), которое двигает только свой svg через svg.querySelector и tl; без document и window"),
    ];

    public static GraphicsCheck Check(SceneDirection plan, Dictionary<string, DrawnGraphic> drawn)
    {
        var errors = new List<string>();
        var notes = new List<string>();
        var clean = new Dictionary<string, DrawnGraphic>();

        foreach (var name in plan.Graphics.Keys.Where(k => !drawn.ContainsKey(k)))
            errors.Add(Fail("graphics.set", $"/graphics/{name}: the plan has graphic {name}, draw it under this key"));
        foreach (var name in drawn.Keys.Where(k => !plan.Graphics.ContainsKey(k)))
            errors.Add(Fail("graphics.set", $"/graphics/{name}: the plan has no graphic {name}, draw only {string.Join(", ", plan.Graphics.Keys)}"));

        foreach (var (name, spec) in plan.Graphics)
        {
            if (!drawn.TryGetValue(name, out var graphic))
                continue;
            var path = $"/graphics/{name}";
            var parts = Svg(graphic.Svg, $"{path}/svg", errors, notes, out var svg);
            States(spec, graphic.Values, parts, $"{path}/values", errors);
            if (graphic.Code is { } code && Global().Match(code) is { Success: true } global)
                errors.Add(Fail("graphics.code", $"{path}/code: it uses {global.Value}; move only the parts of its own svg: svg.querySelector('[data-part=\"…\"]') and tl"));
            if (svg is not null)
                clean[name] = graphic with { Svg = svg };
        }
        return new(clean, errors, notes);
    }

    public static SceneDirection Apply(SceneDirection plan, Dictionary<string, DrawnGraphic> drawn) =>
        plan with
        {
            Graphics = plan.Graphics.ToDictionary(g => g.Key, g => drawn.TryGetValue(g.Key, out var d) ? g.Value with { Svg = d.Svg, Values = d.Values.Clone(), Code = d.Code } : g.Value),
        };

    static Dictionary<string, HashSet<string>> Svg(string source, string path, List<string> errors, List<string> notes, out string? svg)
    {
        svg = null;
        if (TextElement().Match(source) is { Success: true } text)
            errors.Add(Fail("graphics.text", $"{path}: it has a {text.Groups[1].Value} element; draw no text in the graphic, captions are separate elements of the plan"));
        try
        {
            var result = SvgSanitizer.Sanitize(source);
            var root = XElement.Parse(result.Svg);
            if (root.Attribute("viewBox") is null)
                errors.Add(Fail("graphics.svg", $"{path}: the root svg has no viewBox; add viewBox=\"0 0 W H\" so the graphic scales to its box"));
            foreach (var removed in result.Removed.Distinct().Where(r => !r.StartsWith("element text") && !r.StartsWith("element tspan") && !r.StartsWith("element textPath")))
                notes.Add($"{path}: removed {removed}");
            svg = result.Svg;
            return root.DescendantsAndSelf()
                .Where(e => e.Attribute("data-part") is not null)
                .GroupBy(e => e.Attribute("data-part")!.Value)
                .ToDictionary(g => g.Key, g => g.Select(e => e.Name.LocalName).ToHashSet());
        }
        catch (Exception e) when (e is SvgRejectedException or System.Xml.XmlException)
        {
            errors.Add(Fail("graphics.svg", $"{path}: {e.Message}; answer one <svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"…\"> document"));
            return [];
        }
    }

    static void States(GraphicSpec spec, JsonElement values, Dictionary<string, HashSet<string>> parts, string path, List<string> errors)
    {
        if (values.ValueKind != JsonValueKind.Object)
        {
            errors.Add(Fail("graphics.states", $"{path}: values must be an object {{ state: {{ part: {{ property: value }} }} }} with states {string.Join(", ", spec.States.Keys)}"));
            return;
        }
        var states = values.EnumerateObject().Select(s => s.Name).ToList();
        var missing = spec.States.Keys.Except(states).ToList();
        var extra = states.Except(spec.States.Keys).ToList();
        if (missing.Count > 0 || extra.Count > 0)
            errors.Add(Fail("graphics.states", $"{path}: states are {string.Join(", ", states)}, the plan names {string.Join(", ", spec.States.Keys)}; give values for exactly these states"));

        string? first = null;
        HashSet<string>? shape = null;
        foreach (var state in values.EnumerateObject())
        {
            var statePath = $"{path}/{state.Name}";
            if (state.Value.ValueKind != JsonValueKind.Object)
            {
                errors.Add(Fail("graphics.states", $"{statePath}: a state is an object {{ part: {{ property: value }} }}"));
                continue;
            }
            var keys = new HashSet<string>();
            foreach (var part in state.Value.EnumerateObject())
            {
                var partPath = $"{statePath}/{part.Name}";
                if (!parts.TryGetValue(part.Name, out var elements))
                    errors.Add(Fail("graphics.parts", $"{partPath}: the svg has no element with data-part=\"{part.Name}\"; mark the element or use one of: {string.Join(", ", parts.Keys)}"));
                if (part.Value.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(Fail("graphics.props", $"{partPath}: a part is an object {{ property: value }}"));
                    continue;
                }
                foreach (var prop in part.Value.EnumerateObject())
                {
                    keys.Add($"{part.Name}.{prop.Name}");
                    Property(prop, elements, $"{partPath}/{prop.Name}", errors);
                }
            }
            if (shape is null)
                (first, shape) = (state.Name, keys);
            else if (!shape.SetEquals(keys))
                errors.Add(Fail("graphics.states", $"{statePath}: it sets {string.Join(", ", keys.Order())}, state {first} sets {string.Join(", ", shape.Order())}; every state sets the same parts and properties"));
        }
    }

    static void Property(JsonProperty prop, HashSet<string>? elements, string path, List<string> errors)
    {
        var value = prop.Value;
        if (Colors.Contains(prop.Name))
        {
            if (value.ValueKind != JsonValueKind.String)
                errors.Add(Fail("graphics.props", $"{path}: {prop.Name} is a color string like \"#5E9E5A\""));
        }
        else if (Numbers.Contains(prop.Name))
        {
            if (value.ValueKind != JsonValueKind.Number)
                errors.Add(Fail("graphics.props", $"{path}: {prop.Name} is a number"));
            else if (prop.Name == "opacity" && value.GetDouble() is < 0 or > 1)
                errors.Add(Fail("graphics.props", $"{path}: opacity is {value.GetDouble()}, keep it from 0 to 1"));
            else if (prop.Name == "scale" && value.GetDouble() <= 0)
                errors.Add(Fail("graphics.props", $"{path}: scale is {value.GetDouble()}, keep it above 0; hide a part with opacity 0"));
        }
        else if (prop.Name == Morph)
        {
            if (value.ValueKind != JsonValueKind.String)
                errors.Add(Fail("graphics.props", $"{path}: morph is the path data d of the new shape"));
            if (elements is not null && elements.Any(e => e != "path"))
                errors.Add(Fail("graphics.props", $"{path}: morph changes the shape of a path, this part is {string.Join(", ", elements)}; draw it as a path or change it with other properties"));
        }
        else
            errors.Add(Fail("graphics.props", $"{path}: unknown property; use {string.Join(", ", Colors.Concat(Numbers).Append(Morph))}"));
    }

    static string Fail(string code, string message) => message;

    [GeneratedRegex(@"<\s*(text|tspan|textPath)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TextElement();

    [GeneratedRegex(@"\b(document|window)\b")]
    private static partial Regex Global();
}
