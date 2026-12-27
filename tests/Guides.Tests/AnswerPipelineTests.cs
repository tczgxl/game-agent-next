using GameAgent.Inference;
using GameAgent.Session;

namespace Guides.Tests;

public sealed class AnswerPipelineTests(SampleGuide sample) : IClassFixture<SampleGuide>
{
    [Theory]
    [MemberData(nameof(PlayerQuestionsTests.Questions), MemberType = typeof(PlayerQuestionsTests))]
    public async Task EachQuestionDeliversTheIntendedCardAndRespectsHintOnly(string id, string question)
    {
        var expected = Assert.Single(sample.Pack.Entries, x => x.Id == id);
        await using var engine = new LocalEngine(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var qa = new Questions(engine, _ => throw new InvalidOperationException("No screenshot available."));
        var screen = new Scene(null, null, null, 13);
        var context = new GameContext(sample.Pack.Game, sample.Repository, null);
        var direct = await qa.Ask(question, screen, context, default);
        Assert.Equal(expected.Answer, direct.Text);
        Assert.Null(direct.Box);
        var hint = await qa.Ask(question + "，只给提示。", screen, context, default);
        Assert.Equal(expected.Hint, hint.Text);
        Assert.DoesNotContain(expected.Answer, hint.Text);
        Assert.Null(hint.Box);
    }
}
