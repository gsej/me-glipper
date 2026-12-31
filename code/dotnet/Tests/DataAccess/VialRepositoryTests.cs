using Api.Controllers.Models;
using Api.DataAccess;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using Microsoft.Data.Sqlite;

namespace Tests.DataAccess;

public class VialRepositoryTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"vial-repo-tests-{Guid.NewGuid():N}.db");
    private readonly VialRepository _repository;
    private static readonly DateOnly Started = new(2025, 3, 14);
    private static readonly DateOnly Finished = new(2025, 4, 11);

    public VialRepositoryTests()
    {
        DatabaseMigrator.Migrate($"Data Source={_dbPath}");
        _repository = new VialRepository($"Data Source={_dbPath}");
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    [Fact]
    public async Task AddThenGetById_RoundTripsAllFields()
    {
        var id = Guid.NewGuid();
        await _repository.AddAsync(new VialEntity(id, "alice", TestMedications.TirzepatideId, 10.5m, 2.25m, Started, Finished));

        var vial = await _repository.GetByIdAsync(id, "alice");

        using var _ = new AssertionScope();
        vial.Should().NotBeNull();
        vial!.VialId.Should().Be(id);
        vial.UserId.Should().Be("alice");
        vial.MedicationId.Should().Be(TestMedications.TirzepatideId);
        vial.MedicationName.Should().Be("Tirzepatide");
        vial.InitialAmountMg.Should().Be(10.5m);
        vial.InitialVolumeMl.Should().Be(2.25m);
        vial.StartedOn.Should().Be(Started);
        vial.FinishedOn.Should().Be(Finished);
        // Not given a remaining amount, a vial is full.
        vial.RemainingMg.Should().Be(10.5m);
        vial.Notes.Should().BeNull();
        vial.Description.Should().BeNull();
        vial.Ineffective.Should().BeFalse();
    }

    [Fact]
    public async Task AddThenUpdate_RoundTripsTheNote_AndStoresABlankNoteAsNone()
    {
        var vial = new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started, notes: "From the pharmacy");
        await _repository.AddAsync(vial);
        (await _repository.GetByIdAsync(vial.VialId, "alice"))!.Notes.Should().Be("From the pharmacy");

        vial.Notes = "  ";
        await _repository.UpdateAsync(vial);

        (await _repository.GetByIdAsync(vial.VialId, "alice"))!.Notes.Should().BeNull();
    }

    [Fact]
    public async Task AddThenUpdate_RoundTripsTheDescription_AndStoresABlankDescriptionAsNone()
    {
        var vial = new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started, description: "Blue Pep Pen");
        await _repository.AddAsync(vial);
        (await _repository.GetByIdAsync(vial.VialId, "alice"))!.Description.Should().Be("Blue Pep Pen");

        vial.Description = "  ";
        await _repository.UpdateAsync(vial);

        (await _repository.GetByIdAsync(vial.VialId, "alice"))!.Description.Should().BeNull();
    }

    [Fact]
    public async Task Add_AllowsTheSameDescriptionOnTwoVials()
    {
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started, Finished, description: "Blue Pep Pen"));
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.TirzepatideId, 10m, 2m, Started, description: "Blue Pep Pen"));

        (await _repository.GetAllAsync()).Should().HaveCount(2).And.OnlyContain(v => v.Description == "Blue Pep Pen");
    }

    [Fact]
    public async Task SetIneffective_TogglesTheFlagOnly_AndIsScopedToTheOwner()
    {
        var vial = new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started, notes: "From the pharmacy");
        await _repository.AddAsync(vial);

        (await _repository.SetIneffectiveAsync(vial.VialId, "bob", true)).Should().BeFalse();
        (await _repository.GetByIdAsync(vial.VialId, "alice"))!.Ineffective.Should().BeFalse();

        (await _repository.SetIneffectiveAsync(vial.VialId, "alice", true)).Should().BeTrue();
        var updated = await _repository.GetByIdAsync(vial.VialId, "alice");
        updated!.Ineffective.Should().BeTrue();
        updated.Notes.Should().Be("From the pharmacy");

        (await _repository.SetIneffectiveAsync(vial.VialId, "alice", false)).Should().BeTrue();
        (await _repository.GetByIdAsync(vial.VialId, "alice"))!.Ineffective.Should().BeFalse();
    }

    [Fact]
    public async Task GetById_ForAnotherUsersVial_ReturnsNull()
    {
        var id = Guid.NewGuid();
        await _repository.AddAsync(new VialEntity(id, "alice", TestMedications.SemaglutideId, 5m, 2m, Started));

        (await _repository.GetByIdAsync(id, "bob")).Should().BeNull();
    }

    [Fact]
    public async Task Add_ASecondActiveVialOfTheSameMedication_Throws()
    {
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started));

        var act = () => _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 10m, 3m, Started));

        (await act.Should().ThrowAsync<SqliteException>())
            .Which.Should().Match<SqliteException>(e => VialRepository.IsActiveVialConflict(e));
    }

    [Fact]
    public async Task Add_AllowsManyFinishedVialsAlongsideOneActive()
    {
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started, Finished));
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Finished, new DateOnly(2025, 5, 9)));
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 10m, 2m, new DateOnly(2025, 5, 9)));

        (await _repository.GetAllAsync()).Should().HaveCount(3);
        (await _repository.GetActiveAsync("alice")).Should().ContainSingle(v => v.InitialAmountMg == 10m);
    }

    [Fact]
    public async Task Update_ChangesTheAmountsStartDateAndRemainingAmount()
    {
        var vial = new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started);
        await _repository.AddAsync(vial);

        vial.InitialAmountMg = 10m;
        vial.InitialVolumeMl = 3m;
        vial.StartedOn = new DateOnly(2025, 4, 1);
        vial.RemainingMg = 7.25m;
        await _repository.UpdateAsync(vial);

        var updated = await _repository.GetByIdAsync(vial.VialId, "alice");
        updated!.InitialAmountMg.Should().Be(10m);
        updated.InitialVolumeMl.Should().Be(3m);
        updated.StartedOn.Should().Be(new DateOnly(2025, 4, 1));
        updated.RemainingMg.Should().Be(7.25m);
        updated.FinishedOn.Should().BeNull();
    }

    [Fact]
    public async Task Finish_SetsTheFinishDate_AndTheVialIsNoLongerActive()
    {
        var vial = new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started);
        await _repository.AddAsync(vial);

        await _repository.FinishAsync(vial.VialId, Finished);

        (await _repository.GetByIdAsync(vial.VialId, "alice"))!.FinishedOn.Should().Be(Finished);
        (await _repository.GetActiveAsync("alice")).Should().BeEmpty();
    }

    [Fact]
    public async Task GetActive_ForAUser_ReturnsOnlyTheirActiveVials_InMedicationDisplayOrder()
    {
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.RetatrutideId, 12m, 2m, Started));
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started));
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.TirzepatideId, 10m, 2m, Started, Finished));
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "bob", TestMedications.SemaglutideId, 3m, 1m, Started));

        var vials = await _repository.GetActiveAsync("alice");

        vials.Select(v => v.MedicationName).Should().Equal("Semaglutide", "Retatrutide");
        vials.Should().OnlyContain(v => v.UserId == "alice");
    }

    [Fact]
    public async Task GetAll_ReturnsEveryUsersVials_ActiveAndFinished()
    {
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started, Finished));
        await _repository.AddAsync(new VialEntity(Guid.NewGuid(), "bob", TestMedications.SemaglutideId, 3m, 1m, Started));

        var vials = await _repository.GetAllAsync();

        vials.Select(v => v.UserId).Should().BeEquivalentTo("alice", "bob");
    }

    [Fact]
    public async Task HardDelete_RemovesTheVial()
    {
        var vial = new VialEntity(Guid.NewGuid(), "alice", TestMedications.SemaglutideId, 5m, 2m, Started);
        await _repository.AddAsync(vial);

        await _repository.HardDeleteAsync(vial);

        (await _repository.GetAllAsync()).Should().BeEmpty();
    }
}
