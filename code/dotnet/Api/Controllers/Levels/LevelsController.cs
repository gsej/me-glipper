using Api.Controllers.Models;
using Api.DataAccess;
using Api.Filters;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers.Levels;

[ApiController]
[Route("api/levels")]
[ServiceFilter(typeof(ApiKeyAuthFilter))]
public class LevelsController : ControllerBase
{
    // Sampling resolution for the chart series. 6 h is plenty for these multi-day half-lives
    // and keeps payloads modest even over a long history; dose instants are added on top so
    // each dose's start is captured exactly (the first-order peak comes later, at ~Tmax).
    private static readonly TimeSpan SeriesStep = TimeSpan.FromHours(6);

    // How far past now the series runs, as a fraction of the history span (first dose -> now).
    // The charts show past and future 80/20, i.e. future = past / 4, and no range can show more
    // past than the whole history, so this covers every range in one response. The projection
    // assumes no further doses.
    private const double ForecastFraction = 0.25;

    private readonly DoseRepository _doseRepository;
    private readonly MedicationRepository _medicationRepository;
    private readonly VialRepository _vialRepository;
    private readonly NextDoseService _nextDoseService;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public LevelsController(
        DoseRepository doseRepository,
        MedicationRepository medicationRepository,
        VialRepository vialRepository,
        NextDoseService nextDoseService,
        IHttpContextAccessor httpContextAccessor)
    {
        _doseRepository = doseRepository;
        _medicationRepository = medicationRepository;
        _vialRepository = vialRepository;
        _nextDoseService = nextDoseService;
        _httpContextAccessor = httpContextAccessor;
    }

    [HttpGet("series")]
    public async Task<LevelSeriesResponse> GetSeries()
    {
        var dosed = await GetDosedDrugsAsync();
        var now = DateTime.UtcNow;

        if (dosed.Count == 0)
            return new LevelSeriesResponse(now, Array.Empty<DateTime>(), Array.Empty<DrugLevelSeries>());

        var allDoseTimes = dosed.SelectMany(x => x.Doses).Select(d => d.TakenAt).ToList();
        var start = allDoseTimes.Min();
        var end = now + (now - start) * ForecastFraction;
        var times = BuildTimeGrid(start, now, end, allDoseTimes);

        var series = dosed
            .Select(x => new DrugLevelSeries(
                x.Drug.Name,
                DrugLevelCalculator.AmountRemainingSeriesMg(x.Doses, times, x.Drug, AbsorptionModel.FirstOrder)))
            .ToList();

        return new LevelSeriesResponse(now, times, series);
    }

    /// <summary>
    /// When the next dose of each medication is due (last dose + its dosing interval). Only
    /// medications currently being taken are included: never-taken ones, and ones whose next
    /// dose was due more than <see cref="NextDoseRules.NotCurrentAfterOverdue"/> ago, are left out.
    /// Paused medications are included, with their PausedAt.
    /// </summary>
    [HttpGet("next-doses")]
    public async Task<NextDosesResponse> GetNextDoses()
    {
        var userId = (string)_httpContextAccessor.HttpContext!.Items[ApiKeyAuthFilter.UserIdKeyname]!;
        return new NextDosesResponse(await _nextDoseService.GetNextDosesAsync(userId, DateTime.UtcNow));
    }

    /// <summary>
    /// The medications the current user has actually dosed (in display order), as calculator
    /// parameters paired with those doses. Doses drawn from an ineffective vial are left out.
    /// Medications with no doses are excluded (no zero rows / empty series for untaken
    /// medications).
    /// </summary>
    private async Task<IReadOnlyList<(DrugParameters Drug, List<DoseInput> Doses)>> GetDosedDrugsAsync()
    {
        var userId = (string)_httpContextAccessor.HttpContext!.Items[ApiKeyAuthFilter.UserIdKeyname]!;
        var ineffectiveVialIds = (await _vialRepository.GetForUserAsync(userId))
            .Where(v => v.Ineffective)
            .Select(v => v.VialId)
            .ToHashSet();
        var entities = (await _doseRepository.GetAllAsync(userId))
            .Where(e => e.VialId is not { } vialId || !ineffectiveVialIds.Contains(vialId));
        var medications = await _medicationRepository.GetAllAsync();

        return medications
            .Select(m => (
                Drug: new DrugParameters(m.Name, m.HalfLifeHours, m.Bioavailability, m.TmaxHours),
                Doses: entities
                    .Where(e => e.MedicationId == m.MedicationId)
                    .Select(e => new DoseInput(e.TakenAt, (double)e.DoseAmountMg))
                    .ToList()))
            .Where(x => x.Doses.Count > 0)
            .ToList();
    }

    /// <summary>
    /// A shared ascending x-axis from the first dose to <paramref name="end"/> (past now, for the
    /// projection): a fixed-step grid plus the exact dose instants (so each dose's start lands on a
    /// sample), <paramref name="now"/> (where history meets projection) and <paramref name="end"/>.
    /// </summary>
    private static IReadOnlyList<DateTime> BuildTimeGrid(DateTime start, DateTime now, DateTime end, IEnumerable<DateTime> doseTimes)
    {
        var grid = new SortedSet<DateTime>();
        for (var t = start; t < end; t += SeriesStep)
            grid.Add(t);
        grid.Add(now);
        grid.Add(end);
        foreach (var dt in doseTimes)
            if (dt >= start && dt <= now)
                grid.Add(dt);
        return grid.ToList();
    }
}
