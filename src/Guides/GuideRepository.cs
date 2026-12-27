using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace GameAgent.Guides;

/// <summary>One in-memory index per active guide pack. Scores measure text relevance only.</summary>
public sealed partial class GuideRepository : IGuideRepository, IDisposable
{
    private readonly SqliteConnection _database = new("Data Source=:memory:;Pooling=False");
    private readonly Lock _gate = new();
    private Document[] _documents = [];
    private Dictionary<string, int> _frequencies = [];
    private bool _disposed;

    public GuideRepository()
    {
        _database.Open();
        using var create = _database.CreateCommand();
        create.CommandText = "CREATE VIRTUAL TABLE guide USING fts5(terms, tokenize='unicode61')";
        create.ExecuteNonQuery();
    }

    public void Load(GuidePack pack)
    {
        GuideFiles.SerializeValidated(pack);
        var documents = pack.Entries.Select(entry => new Document(Copy(entry))).ToArray();
        var frequencies = documents.SelectMany(doc => doc.Terms).CountBy(t => t).ToDictionary();

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var transaction = _database.BeginTransaction();
            using var command = _database.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM guide";
            command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO guide(rowid, terms) VALUES($id, $terms)";
            var id = command.Parameters.Add("$id", SqliteType.Integer);
            var terms = command.Parameters.Add("$terms", SqliteType.Text);
            for (int i = 0; i < documents.Length; i++)
            {
                id.Value = i + 1;
                terms.Value = string.Join(' ', documents[i].Terms);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            _documents = documents;
            _frequencies = frequencies;
        }
    }

    public IReadOnlyList<GuideHit> Search(string query, IReadOnlySet<string>? facts = null, int limit = 3)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 256 || limit < 1) return [];
        var phrase = new Phrase(query);
        if (phrase.Terms.Count == 0) return [];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var search = _database.CreateCommand();
            search.CommandText = "SELECT rowid FROM guide WHERE guide MATCH $query";
            // MATCH has its own query language. Quote each pre-tokenized term as well as binding SQL.
            search.Parameters.AddWithValue("$query", string.Join(" OR ", phrase.Terms.Select(t => $"\"{t}\"")));
            using var matches = search.ExecuteReader();
            var hits = new List<GuideHit>();
            while (matches.Read())
            {
                var doc = _documents[matches.GetInt32(0) - 1];
                if (facts is { Count: > 0 } && doc.Entry.RequiredFacts is { Length: > 0 } required &&
                    !required.All(facts.Contains))
                    continue;
                double score = Score(doc, phrase);
                if (score > 0) hits.Add(new GuideHit(doc.Entry, score));
            }
            return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Entry.Id, StringComparer.Ordinal)
                .Take(limit).Select(h => h with { Entry = Copy(h.Entry) }).ToArray();
        }
    }

    private double Score(Document doc, Phrase query)
    {
        if (doc.Phrases.Any(p => p.Text == query.Text)) return 1;

        int matched = 0, unique = 0;
        foreach (var term in query.Terms)
        {
            if (!doc.Terms.Contains(term)) continue;
            matched++;
            if (_frequencies[term] == 1) unique++;
        }
        bool keyword = doc.Keywords.Any(k => k.Length >= 2 && query.Text.Contains(k, StringComparison.Ordinal));
        if (matched == 0 || unique == 0 && !keyword) return 0;
        double coverage = (double)matched / query.Terms.Count;
        double similarity = doc.Phrases.Max(p =>
            2d * p.Terms.Count(query.Terms.Contains) / (p.Terms.Count + query.Terms.Count));

        // Avoid answering long unrelated queries on the strength of one incidental bigram.
        if (coverage < (keyword ? 0.09 : 0.20) || matched == 1 && !keyword && coverage < 0.5) return 0;
        // A verbatim author-specified keyword is stronger evidence than incidental term overlap.
        double score = 0.27 * coverage + 0.25 * similarity +
                       0.10 * unique / matched + (keyword ? 0.38 : 0);
        return score >= 0.29 ? Math.Min(score, 0.99) : 0;
    }

    private sealed class Document
    {
        public GuideEntry Entry { get; }
        public string[] Keywords { get; }
        public Phrase[] Phrases { get; }
        public HashSet<string> Terms { get; }

        public Document(GuideEntry entry)
        {
            Entry = entry;
            Keywords = entry.Keywords.Select(Clean).ToArray();
            var texts = entry.Questions.Prepend(entry.Title).Concat(entry.Keywords);
            if (entry.Clue is not null) texts = texts.Append(entry.Clue);
            if (entry.Chapter is not null) texts = texts.Append(entry.Chapter + " " + entry.Title);
            Phrases = texts.Select(text => new Phrase(text)).ToArray();
            Terms = Phrases.SelectMany(p => p.Terms).ToHashSet(StringComparer.Ordinal);
        }
    }

    private sealed class Phrase
    {
        public string Text { get; }
        public HashSet<string> Terms { get; }

        public Phrase(string text)
        {
            Text = Clean(text);
            Terms = Tokens(Text).ToHashSet(StringComparer.Ordinal);
        }
    }

    [GeneratedRegex("请问|请教|请告诉我|怎么才能|要怎么|怎么样|怎么办|怎么|为什么|如何|哪里|哪儿|什么|怎样|有没有|帮我|只给个?提示|给[个点]提示|不要剧透|不剧透|别剧透|[的了吗呢啊呀嘛]")]
    private static partial Regex Fillers();

    private static string Clean(string text) =>
        Fillers().Replace(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), "").Trim(' ', ',', '.', '。', '?', '!');

    // Overlapping Han bigrams keep partial Chinese terms searchable without a dictionary.
    // Other letters and digits are indexed as words, e.g. "white hole" and "Feldspar".
    private static IEnumerable<string> Tokens(string text)
    {
        static bool IsHan(char c) => c is >= '\u3400' and <= '\u9fff';
        for (int i = 0; i < text.Length;)
        {
            if (IsHan(text[i]))
            {
                if (i + 1 < text.Length && IsHan(text[i + 1]))
                    yield return text.Substring(i, 2);
                i++;
            }
            else if (char.IsLetterOrDigit(text[i]))
            {
                int start = i++;
                while (i < text.Length && !IsHan(text[i]) && char.IsLetterOrDigit(text[i])) i++;
                yield return text[start..i];
            }
            else i++;
        }
    }

    private static GuideEntry Copy(GuideEntry entry) => entry with
    {
        Questions = [.. entry.Questions],
        Keywords = [.. entry.Keywords],
        RequiredFacts = entry.RequiredFacts?.ToArray(),
        Region = entry.Region?.ToArray()
    };

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _database.Dispose();
        }
    }
}
