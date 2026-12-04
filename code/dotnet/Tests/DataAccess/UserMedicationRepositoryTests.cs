using Api.Controllers.Models;
using Api.DataAccess;
using AwesomeAssertions;

namespace Tests.DataAccess;

public class UserMedicationRepositoryTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"user-medication-repo-tests-{Guid.NewGuid():N}.db");
    private readonly UserMedicationRepository _repository;

    public UserMedicationRepositoryTests()
    {
        DatabaseMigrator.Migrate($"Data Source={_dbPath}");
        _repository = new UserMedicationRepository($"Data Source={_dbPath}");
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    [Fact]
    public async Task UpsertThenGetAll_RoundTripsAWholeDayOverride()
    {
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 10));

        var settings = await _repository.GetAllAsync("alice");

        settings.Should().ContainSingle();
        settings[0].UserId.Should().Be("alice");
        settings[0].MedicationId.Should().Be(TestMedications.SemaglutideId);
        settings[0].MedicationName.Should().Be("Semaglutide");
        settings[0].DosingIntervalDays.Should().Be(10);
    }

    [Fact]
    public async Task Upsert_ReplacesTheExistingRowForTheSameUserAndMedication()
    {
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 10));

        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 14));

        var settings = await _repository.GetAllAsync("alice");
        settings.Should().ContainSingle();
        settings[0].DosingIntervalDays.Should().Be(14);
    }

    [Fact]
    public async Task Upsert_WithNull_StoresAnExplicitUseDefaultSetting()
    {
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 10));

        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, null));

        var settings = await _repository.GetAllAsync("alice");
        settings.Should().ContainSingle();
        settings[0].DosingIntervalDays.Should().BeNull();
    }

    [Fact]
    public async Task GetAll_ForAUser_ReturnsOnlyTheirSettings_InMedicationDisplayOrder()
    {
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.RetatrutideId, 8));
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 10));
        await _repository.UpsertAsync(
            new UserMedicationEntity("bob", TestMedications.SemaglutideId, 12));

        var settings = await _repository.GetAllAsync("alice");

        settings.Select(s => s.MedicationName).Should().Equal("Semaglutide", "Retatrutide");
        settings.Should().OnlyContain(s => s.UserId == "alice");
    }

    [Fact]
    public async Task GetAll_NoArgs_ReturnsEveryUsersSettings()
    {
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 10));
        await _repository.UpsertAsync(
            new UserMedicationEntity("bob", TestMedications.SemaglutideId, 12));

        var settings = await _repository.GetAllAsync();

        settings.Select(s => s.UserId).Should().BeEquivalentTo("alice", "bob");
    }

    [Fact]
    public async Task HardDelete_RemovesOnlyThatUserAndMedicationSetting()
    {
        var setting = new UserMedicationEntity("alice", TestMedications.SemaglutideId, 10);
        await _repository.UpsertAsync(setting);
        await _repository.UpsertAsync(
            new UserMedicationEntity("bob", TestMedications.SemaglutideId, 12));

        await _repository.HardDeleteAsync(setting);

        (await _repository.GetAllAsync("alice")).Should().BeEmpty();
        (await _repository.GetAllAsync("bob")).Should().ContainSingle();
    }

    [Fact]
    public async Task SetPausedAt_WithNoExistingRow_CreatesOneWithTheDefaultInterval()
    {
        var pausedAt = new DateTime(2026, 12, 3, 9, 15, 0, DateTimeKind.Utc);

        await _repository.SetPausedAtAsync("alice", TestMedications.RetatrutideId, pausedAt);

        var setting = (await _repository.GetAllAsync("alice")).Should().ContainSingle().Subject;
        setting.MedicationId.Should().Be(TestMedications.RetatrutideId);
        setting.DosingIntervalDays.Should().BeNull();
        setting.PausedAt.Should().Be(pausedAt);
        setting.PausedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task SetPausedAt_KeepsTheExistingInterval_AndUpsertKeepsThePause()
    {
        var pausedAt = new DateTime(2026, 12, 3, 9, 15, 0, DateTimeKind.Utc);
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 10));

        await _repository.SetPausedAtAsync("alice", TestMedications.SemaglutideId, pausedAt);
        await _repository.UpsertAsync(
            new UserMedicationEntity("alice", TestMedications.SemaglutideId, 14));

        var setting = (await _repository.GetAllAsync("alice")).Should().ContainSingle().Subject;
        setting.DosingIntervalDays.Should().Be(14);
        setting.PausedAt.Should().Be(pausedAt);
    }

    [Fact]
    public async Task ClearPausedAt_ResumesOnlyThatUserAndMedication()
    {
        var pausedAt = new DateTime(2026, 12, 3, 9, 15, 0, DateTimeKind.Utc);
        await _repository.SetPausedAtAsync("alice", TestMedications.SemaglutideId, pausedAt);
        await _repository.SetPausedAtAsync("alice", TestMedications.RetatrutideId, pausedAt);
        await _repository.SetPausedAtAsync("bob", TestMedications.SemaglutideId, pausedAt);

        await _repository.ClearPausedAtAsync("alice", TestMedications.SemaglutideId);

        var alice = await _repository.GetAllAsync("alice");
        alice.Single(s => s.MedicationId == TestMedications.SemaglutideId).PausedAt.Should().BeNull();
        alice.Single(s => s.MedicationId == TestMedications.RetatrutideId).PausedAt.Should().Be(pausedAt);
        (await _repository.GetAllAsync("bob")).Single().PausedAt.Should().Be(pausedAt);
    }

    [Fact]
    public async Task ClearPausedAt_WithNoRow_CreatesNothing()
    {
        await _repository.ClearPausedAtAsync("alice", TestMedications.SemaglutideId);

        (await _repository.GetAllAsync("alice")).Should().BeEmpty();
    }
}
