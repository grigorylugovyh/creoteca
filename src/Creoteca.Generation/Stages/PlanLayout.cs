using System.Globalization;
using System.Text;
using Creoteca.Render.Capture;

namespace Creoteca.Generation.Stages;

public static class PlanLayout
{
    const double Tolerance = 2;

    public static IReadOnlyList<PlanElement> Placed(CreativeDirection? direction) =>
        direction?.Elements is { } elements ? [.. elements.Where(e => e.Box is not null)] : [];

    public static string Css(CreativeDirection? direction)
    {
        var css = new StringBuilder();
        foreach (var e in Placed(direction))
        {
            var box = e.Box!;
            css.Append($"[data-id=\"{e.Id}\"] {{ position: absolute !important; left: {N(box.X)}px !important; top: {N(box.Y)}px !important; width: {N(box.W)}px !important; height: {N(box.H)}px !important; margin: 0 !important; box-sizing: border-box !important; z-index: {e.Layer ?? 0} !important;");
            if (e is { Text: not null, FontSize: > 0 })
            {
                var body = e.Font == "body";
                var family = body ? direction!.Fonts.Body : direction!.Fonts.Heading;
                css.Append($" padding: 0 !important; font-family: \"{family}\", sans-serif !important; font-weight: {(body ? PlanGeometry.BodyWeight : PlanGeometry.HeadingWeight)} !important; font-size: {N(e.FontSize!.Value)}px !important; line-height: {N(PlanGeometry.LineHeight)} !important; letter-spacing: normal !important;");
                css.Append($" }}\n[data-id=\"{e.Id}\"] * {{ font-family: inherit !important; font-weight: inherit !important; font-size: inherit !important; line-height: inherit !important; letter-spacing: inherit !important;");
            }
            css.Append(" }\n");
        }
        return css.ToString();
    }

    const double HiddenOpacity = 0.05;

    public static async Task<List<string>> CheckAsync(PlayerSession session, IReadOnlyList<PlanElement> placed)
    {
        var errors = new List<string>();
        foreach (var e in placed)
        {
            var shown = e.Enter.At + e.Enter.Duration + 0.1;
            var at = await session.PlacementAsync(e.Id, e.Exit is { } exit ? Math.Min(shown, (e.Enter.At + e.Enter.Duration + exit.At) / 2) : shown);
            var box = e.Box!;
            if (at is { Visible: < HiddenOpacity })
                errors.Add($"#{e.Id}: layout.visible #{e.Id} is invisible at {N(shown)} s (opacity {N(at.Visible)}), the plan shows it from {N(e.Enter.At)} s; check that its tweens end visible and that no autoAlpha or visibility setting hides it before it leaves");
            if (at is null)
                errors.Add($"#{e.Id}: layout.box the plan element #{e.Id} is missing; put an element with data-id=\"{e.Id}\" in the html");
            else if (at.Placed && (Math.Abs(at.X - box.X) > Tolerance || Math.Abs(at.Y - box.Y) > Tolerance || Math.Abs(at.Width - box.W) > Tolerance || Math.Abs(at.Height - box.H) > Tolerance))
                errors.Add($"#{e.Id}: layout.box #{e.Id} stands at x {N(at.X)}, y {N(at.Y)}, {N(at.Width)}×{N(at.Height)} px, the plan box is x {N(box.X)}, y {N(box.Y)}, {N(box.W)}×{N(box.H)} px; make #{e.Id} a direct child of #stage and move it only with transforms");
        }
        return errors;
    }

    static string N(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);
}
