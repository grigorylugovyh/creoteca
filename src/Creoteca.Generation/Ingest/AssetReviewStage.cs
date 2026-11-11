using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Prompts;
using Creoteca.Generation.Stages;
using Microsoft.Extensions.AI;

namespace Creoteca.Generation.Ingest;

public sealed record AssetNote(string Id, string Description, string Verdict, string? Reason, string? Risk, bool? Face = null);

public sealed record AssetReviewReply(List<AssetNote> Assets);

public sealed class AssetReviewStage(StageRunner runner, PromptRegistry prompts)
{
    public const string StageName = "AssetReview";

    public static readonly string[] RejectReasons = ["third-party-brand", "watermark", "real-person", "placeholder", "blurry", "screenshot"];

    public static readonly string[] Risks = ["licensed-character", "brand-on-product"];

    public async Task<StageResult<SiteSnapshot>> RunAsync(SiteSnapshot snapshot, string model, PromptTemplate? prompt = null)
    {
        var page = Path.Combine(snapshot.Directory, "page.html");
        var linked = snapshot.Page.Product is not null && File.Exists(page) ? PageExtractor.LinkedImageAlts(await File.ReadAllTextAsync(page), new Uri(snapshot.FinalUrl)).ToHashSet() : [];
        var others = snapshot.Assets.Where(a => a.Role == "content" && a.Alt is not null && linked.Contains(a.Alt.Trim())).ToList();
        var screened = await AssetScreen.ScreenAsync(snapshot.Directory, [.. snapshot.Assets.Except(others)]);
        var rejected = snapshot.Rejected
            .Concat(others.Select(a => new RejectedAsset(a.Id, a.File, $"other product: the page links this image to another product, «{a.Alt}»")))
            .Concat(screened.Where(s => s.Reason is not null).Select(s => new RejectedAsset(s.Asset.Id, s.Asset.File, s.Reason!))).ToList();
        var candidates = screened.Where(s => s.Reason is null && s.Preview is not null).ToList();
        if (candidates.Count == 0)
        {
            return new(snapshot with { Assets = [.. screened.Where(s => s.Reason is null).Select(s => s.Asset with { Backdrop = s.Backdrop })], Rejected = rejected }, true, "", 0, []);
        }

        prompt ??= prompts.Latest("asset-review", "default");
        var call = new StageCall(
            StageName,
            prompt,
            new Dictionary<string, string>
            {
                ["site"] = snapshot.FinalUrl,
                ["title"] = snapshot.Page.Title ?? "",
                ["images"] = string.Join("\n", candidates.Select((c, i) => $"{i + 1}. {c.Asset.Id}: роль {c.Asset.Role}, alt «{c.Asset.Alt}», {c.Asset.Width}×{c.Asset.Height}")),
                ["reasons"] = string.Join(", ", RejectReasons),
                ["risks"] = string.Join(", ", Risks),
            },
            model,
            new { snapshot = snapshot.Directory, url = snapshot.FinalUrl, assets = candidates.Select(c => c.Asset), rejected },
            prompts.Latest("shared", "fix"),
            Temperature: 0.2,
            Schema: Schemas.Load(prompt.SchemaOr("asset-review")),
            Images: [.. candidates.Select(c => new DataContent(c.Preview!, "image/jpeg"))]);

        var result = await runner.RunAsync(call, reply => Check(reply, candidates.Select(c => c.Asset.Id).ToList()));
        if (result.Value is not { } notes)
            return new(null, false, result.RunId, result.Cost, result.Errors);

        var byId = notes.Assets.ToDictionary(n => n.Id);
        var assets = new List<SiteAsset>();
        foreach (var s in screened.Where(s => s.Reason is null))
        {
            if (!byId.TryGetValue(s.Asset.Id, out var note))
                assets.Add(s.Asset with { Backdrop = s.Backdrop });
            else if (note.Face == true)
                rejected.Add(new RejectedAsset(s.Asset.Id, s.Asset.File, $"real-person: {note.Description}"));
            else if (note.Verdict == "reject")
                rejected.Add(new RejectedAsset(s.Asset.Id, s.Asset.File, $"{note.Reason}: {note.Description}"));
            else
                assets.Add(s.Asset with { Description = note.Description, Risk = note.Risk, Backdrop = s.Backdrop });
        }
        return new(snapshot with { Assets = assets, Rejected = rejected }, true, result.RunId, result.Cost, result.Errors);
    }

    static StageCheck<AssetReviewReply> Check(string reply, List<string> ids)
    {
        var parsed = JsonReply.Parse<AssetReviewReply>(reply);
        if (parsed.Error is not null)
            return new(null, [parsed.Error]);

        var notes = parsed.Value!.Assets ?? [];
        var errors = new List<string>();
        var missing = ids.Except(notes.Select(n => n.Id)).ToList();
        if (missing.Count > 0)
            errors.Add($"/assets: give a verdict for every image, missing: {string.Join(", ", missing)}");
        for (var i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            if (!ids.Contains(note.Id))
                errors.Add($"/assets/{i}/id: \"{note.Id}\" is not in the list, use one of: {string.Join(", ", ids)}");
            else if (notes.Count(n => n.Id == note.Id) > 1 && notes.FindIndex(n => n.Id == note.Id) == i)
                errors.Add($"/assets/{i}/id: \"{note.Id}\" appears more than once");
            if (string.IsNullOrWhiteSpace(note.Description))
                errors.Add($"/assets/{i}/description: describe what is in the image");
            if (note.Verdict is not ("keep" or "reject"))
                errors.Add($"/assets/{i}/verdict: must be \"keep\" or \"reject\", got \"{note.Verdict}\"");
            else if (note.Verdict == "reject" && !RejectReasons.Contains(note.Reason))
                errors.Add($"/assets/{i}/reason: \"{note.Reason}\" is not known, use one of: {string.Join(", ", RejectReasons)}");
            if (note.Risk is not null && !Risks.Contains(note.Risk))
                errors.Add($"/assets/{i}/risk: \"{note.Risk}\" is not known, use null or one of: {string.Join(", ", Risks)}");
        }
        return new(parsed.Value with { Assets = notes }, errors);
    }
}
