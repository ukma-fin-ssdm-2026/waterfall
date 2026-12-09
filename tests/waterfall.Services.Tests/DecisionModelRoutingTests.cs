// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Text;
using Microsoft.Extensions.Options;
using Waterfall.Repository.Entities;
using Waterfall.Services.Configuration;
using Waterfall.Services.Llm;
using Waterfall.Services.Models.Ai;
using Waterfall.Services.Models.Vacancies;

namespace Waterfall.Services.Tests;

/// <summary>
/// Експериментальні тести маршрутизації наміру та ранжування через модель рішень (liquid/d1.3-ultra).
/// </summary>
public sealed class DecisionModelRoutingTests
{
    private readonly FakeChatSessionRepository _chatRepository = new();
    private readonly FakeCatalogService _catalog = new();
    private readonly ScriptedLlmClientProvider _llm = new();
    private readonly FakeLogger<AIConsultantService> _logger = new();
    private readonly Guid _userId = Guid.NewGuid();

    [Fact]
    public async Task PrepareAsync_WhenDecisionModelPredictsChatOnly_SkipsExtractAndRerank()
    {
        _llm.Extract.Respond("""{"skills":["Python"]}""");
        _llm.Rerank.Respond("""{"picks":[]}""");
        _llm.Chat.Stream("Радий допомогти!");

        ChatSessionDB session = await _chatRepository.CreateSessionAsync(_userId, """{"skills":["Python"]}""");
        StubDecisionModelClient decision = new() { SearchProbability = 0.04 };

        AIConsultantService service = new(
            _chatRepository,
            _catalog,
            _llm,
            Options.Create(new AiConsultantOptions()),
            _logger,
            decisionClient: decision);

        AIConsultantTurn turn = await service.PrepareAsync(_userId, session.Id, "Дякую, яка з них краща?");

        Assert.Empty(turn.Vacancies);
        Assert.Equal(0, _llm.Extract.CallCount);
        Assert.Equal(0, _llm.Rerank.CallCount);
        Assert.Equal(1, decision.IntentCallCount);
        Assert.Equal(0, decision.ScoreCallCount);

        StringBuilder answer = new();
        await foreach (AIConsultantStreamItem item in service.StreamAnswerAsync(turn))
        {
            if (item is AIConsultantDelta delta)
            {
                answer.Append(delta.Text);
            }
        }

        Assert.Equal("Радий допомогти!", answer.ToString());
    }

    [Fact]
    public async Task PrepareAsync_WhenDecisionModelScoresCandidates_RanksByProbabilityAndSkipsGenerativeRerank()
    {
        VacancyDto wrongRole = CreateVacancy("Senior Python Architect", WorkFormat.Office, 60, 5000, 6500);
        VacancyDto bestFit = CreateVacancy("Junior Python Backend Developer", WorkFormat.Remote, 6, 1200, 1600);
        VacancyDto secondFit = CreateVacancy("Junior Python Automation Engineer", WorkFormat.Remote, 12, 1250, 1650);
        _catalog.Vacancies.AddRange([wrongRole, bestFit, secondFit]);

        _llm.Extract.Respond("""{"skills":["Python"],"work_format":["remote"],"max_experience_months":12,"min_salary":1200,"intent":"search"}""");
        _llm.Rerank.Respond("""{"picks":[]}""");
        _llm.Chat.Respond("Ось найкращі варіанти.");

        StubDecisionModelClient decision = new()
        {
            SearchProbability = 0.98,
            ScoreResolver = questions =>
                questions.Select((q, i) =>
                {
                    if (q.Instructions.Contains("Junior Python Backend", StringComparison.Ordinal))
                    {
                        return new DecisionScoreResult(q.Key, 1.998, 0.998);
                    }

                    if (q.Instructions.Contains("Automation", StringComparison.Ordinal))
                    {
                        return new DecisionScoreResult(q.Key, 1.827, 0.838);
                    }

                    return new DecisionScoreResult(q.Key, 0.12, 0.002);
                }).ToList()
        };

        AIConsultantService service = new(
            _chatRepository,
            _catalog,
            _llm,
            Options.Create(new AiConsultantOptions()),
            _logger,
            decisionClient: decision);

        AIConsultantTurn turn = await service.PrepareAsync(_userId, null, "Junior Python remote від $1200");

        Assert.Equal(1, _llm.Extract.CallCount);
        Assert.Equal(0, _llm.Rerank.CallCount);
        Assert.Equal(1, decision.IntentCallCount);
        Assert.Equal(1, decision.ScoreCallCount);
        Assert.Equal(2, turn.Vacancies.Count);
        Assert.Equal(bestFit.Id, turn.Vacancies[0].Id);
        Assert.Equal(secondFit.Id, turn.Vacancies[1].Id);
    }

    [Fact]
    public async Task PrepareAsync_WhenDecisionModelUnavailable_FallsBackToExtractAndGenerativeRerank()
    {
        VacancyDto match = CreateVacancy("Junior Python Developer", WorkFormat.Remote, 12, 1300, 1700);
        _catalog.Vacancies.Add(match);

        _llm.Extract.Respond("""{"skills":["Python"],"intent":"search"}""");
        _llm.Rerank.Respond("""{"picks":[{"index":1,"reason":"Підходить за стеком"}]}""");
        _llm.Chat.Respond("Знайдено одну вакансію.");

        StubDecisionModelClient decision = new() { SearchProbability = null, ScoreResolver = _ => null };

        AIConsultantService service = new(
            _chatRepository,
            _catalog,
            _llm,
            Options.Create(new AiConsultantOptions()),
            _logger,
            decisionClient: decision);

        AIConsultantTurn turn = await service.PrepareAsync(_userId, null, "Python");

        Assert.Equal(1, _llm.Extract.CallCount);
        Assert.Equal(1, _llm.Rerank.CallCount);
        Assert.Single(turn.Vacancies);
        Assert.Equal(match.Id, turn.Vacancies[0].Id);
    }

    [Fact]
    public async Task PrepareAsync_WhenCandidatesExceedBatchSize_FansOutInParallelAndMergesGlobally()
    {
        List<VacancyDto> pool = [];
        for (int i = 1; i <= 15; i++)
        {
            pool.Add(CreateVacancy($"Python Role #{i}", WorkFormat.Remote, 12, 1200, 1600));
        }

        _catalog.Vacancies.AddRange(pool);
        _llm.Extract.Respond("""{"skills":["Python"],"intent":"search"}""");
        _llm.Chat.Stream("Готово.");

        StubDecisionModelClient decision = new()
        {
            SearchProbability = 0.99,
            ScoreResolver = questions =>
                questions.Select(q =>
                {
                    if (q.Instructions.Contains("Role #14", StringComparison.Ordinal))
                    {
                        return new DecisionScoreResult(q.Key, 1.99, 0.99);
                    }

                    if (q.Instructions.Contains("Role #3", StringComparison.Ordinal))
                    {
                        return new DecisionScoreResult(q.Key, 1.85, 0.85);
                    }

                    return new DecisionScoreResult(q.Key, 0.40, 0.01);
                }).ToList()
        };

        AIConsultantService service = new(
            _chatRepository,
            _catalog,
            _llm,
            Options.Create(new AiConsultantOptions()),
            _logger,
            decisionClient: decision);

        AIConsultantTurn turn = await service.PrepareAsync(_userId, null, "Python remote");

        Assert.Equal(2, decision.ScoreCallCount);
        Assert.Equal(0, _llm.Rerank.CallCount);
        Assert.Equal(2, turn.Vacancies.Count);
        Assert.Equal("Python Role #14", turn.Vacancies[0].Title);
        Assert.Equal("Python Role #3", turn.Vacancies[1].Title);
    }

    private static VacancyDto CreateVacancy(string title, WorkFormat format, int exp, decimal min, decimal max) =>
        new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Company = "TestCo",
            Description = $"{title} description",
            Category = "IT",
            CategoryGroup = "IT",
            Location = "Київ",
            Experience = $"{exp} міс.",
            ExperienceMonths = exp,
            WorkFormat = format,
            SalaryMin = min,
            SalaryMax = max,
            Currency = "USD",
            Source = JobSource.Djinni,
            SourceUrl = "https://example.com/v",
            Skills = ["Python"],
            PublishedAt = DateTimeOffset.UtcNow,
            IsActive = true
        };

    private sealed class StubDecisionModelClient : IDecisionModelClient
    {
        public double? SearchProbability { get; init; }
        public Func<IReadOnlyList<(string Key, string Instructions)>, IReadOnlyList<DecisionScoreResult>?>? ScoreResolver { get; init; }
        public int IntentCallCount { get; private set; }
        public int ScoreCallCount { get; private set; }

        public Task<double?> ClassifySearchIntentProbabilityAsync(string state, CancellationToken ct = default)
        {
            IntentCallCount++;
            return Task.FromResult(SearchProbability);
        }

        public Task<IReadOnlyList<DecisionScoreResult>?> ScoreCandidatesAsync(
            string state,
            IReadOnlyList<(string Key, string Instructions)> questions,
            CancellationToken ct = default)
        {
            ScoreCallCount++;
            return Task.FromResult(ScoreResolver?.Invoke(questions));
        }
    }
}
