namespace GameAgent.Guides;

public sealed record GuideEntry(
    string Id,
    string Title,
    string[] Questions,
    string Hint,
    string Answer,
    string[] Keywords,
    string[]? RequiredFacts = null,
    double[]? Region = null,
    string? Chapter = null,
    string? Clue = null);

public sealed record GuidePack(
    string Id,
    string Name,
    string Game,
    string Author,
    string Version,
    GuideEntry[] Entries);

public sealed record GuideHit(GuideEntry Entry, double Score);

public interface IGuideRepository
{
    void Load(GuidePack pack);
    IReadOnlyList<GuideHit> Search(string query, IReadOnlySet<string>? facts = null, int limit = 3);
}
