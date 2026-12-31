using System.Net;
using System.Net.Http.Json;
using Api.Controllers.Models;
using AwesomeAssertions;

namespace Tests.Integration;

public class VialsApiTests : IDisposable
{
    private readonly ApiTestFactory _factory = new();
    private static readonly DateOnly Started = new(2025, 3, 14);
    private static readonly DateOnly Finished = new(2025, 4, 11);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task EachEndpoint_WithoutApiKey_ReturnsUnauthorized()
    {
        var client = _factory.CreateClientWithKey(null);
        var id = Guid.NewGuid();

        var responses = new[]
        {
            await client.GetAsync("/api/vials"),
            await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Semaglutide", 5m, 2m, Started)),
            await client.PutAsJsonAsync($"/api/vials/{id}", new UpdateVialRequest(5m, 2m, Started, 5m)),
            await client.PutAsJsonAsync($"/api/vials/{id}/ineffective", new UpdateVialIneffectiveRequest(true)),
            await client.PostAsJsonAsync($"/api/vials/{id}/finish", new FinishVialRequest(Finished)),
            await client.PostAsync($"/api/vials/{id}/reopen", null),
        };

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetVials_WithNoneStarted_ReturnsAnEmptyList()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var vials = await client.GetFromJsonAsync<List<VialRecord>>("/api/vials");

        vials.Should().BeEmpty();
    }

    [Fact]
    public async Task StartThenGet_ReturnsTheVial_UsingTheStoredMedicationName()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var start = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("tirzepatide", 10m, 2.5m, Started));

        start.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await start.Content.ReadFromJsonAsync<VialRecord>();
        var vials = await client.GetFromJsonAsync<List<VialRecord>>("/api/vials");
        vials.Should().ContainSingle().Which.Should().BeEquivalentTo(created);
        vials![0].MedicationName.Should().Be("Tirzepatide");
        vials[0].UserId.Should().Be(ApiTestFactory.AliceUserId);
        vials[0].InitialAmountMg.Should().Be(10m);
        vials[0].InitialVolumeMl.Should().Be(2.5m);
        vials[0].StartedOn.Should().Be(Started);
        vials[0].FinishedOn.Should().BeNull();
    }

    [Fact]
    public async Task Start_WhileAVialOfTheMedicationIsActive_ReturnsConflictAndKeepsTheActiveVial()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var first = await StartAsync(client, "Semaglutide", 5m);

        var second = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Semaglutide", 10m, 3m, Started));

        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))
            .Should().ContainSingle(v => v.VialId == first.VialId);
    }

    [Fact]
    public async Task Start_AfterFinishingTheActiveVial_StartsANewOne()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var first = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync($"/api/vials/{first.VialId}/finish", new FinishVialRequest(Finished));

        var second = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Semaglutide", 10m, 3m, Finished));

        second.StatusCode.Should().Be(HttpStatusCode.Created);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))
            .Should().ContainSingle(v => v.InitialAmountMg == 10m);
    }

    [Fact]
    public async Task Start_ForDifferentMedications_KeepsOneActiveVialOfEach()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await StartAsync(client, "Retatrutide", 12m);
        await StartAsync(client, "Semaglutide", 5m);

        var vials = await client.GetFromJsonAsync<List<VialRecord>>("/api/vials");

        vials!.Select(v => v.MedicationName).Should().Equal("Semaglutide", "Retatrutide");
    }

    [Fact]
    public async Task GetVials_OnlyReturnsTheCallersVials()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        await StartAsync(alice, "Semaglutide", 5m);
        await StartAsync(bob, "Semaglutide", 3m);

        var aliceVials = await alice.GetFromJsonAsync<List<VialRecord>>("/api/vials");
        var bobVials = await bob.GetFromJsonAsync<List<VialRecord>>("/api/vials");

        aliceVials.Should().ContainSingle(v => v.UserId == ApiTestFactory.AliceUserId && v.InitialAmountMg == 5m);
        bobVials.Should().ContainSingle(v => v.UserId == ApiTestFactory.BobUserId && v.InitialAmountMg == 3m);
    }

    [Fact]
    public async Task Start_WithAnUnknownMedication_ReturnsBadRequestAndSavesNothing()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var start = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Ozempic", 5m, 2m, Started));

        start.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(5, 0)]
    [InlineData(-1, 2)]
    [InlineData(5, -1)]
    public async Task Start_WithAnAmountThatIsNotPositive_ReturnsBadRequestAndSavesNothing(decimal amountMg, decimal volumeMl)
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var start = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Semaglutide", amountMg, volumeMl, Started));

        start.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().BeEmpty();
    }

    [Fact]
    public async Task Start_WithoutAStartDateOrMedication_ReturnsBadRequestAndSavesNothing()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var noDate = await client.PostAsJsonAsync("/api/vials", new { medicationName = "Semaglutide", initialAmountMg = 5m, initialVolumeMl = 2m });
        var noMedication = await client.PostAsJsonAsync("/api/vials", new { initialAmountMg = 5m, initialVolumeMl = 2m, startedOn = Started });

        noDate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        noMedication.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().BeEmpty();
    }

    [Fact]
    public async Task Update_CorrectsTheVial()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var put = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(10m, 3m, new DateOnly(2025, 4, 1), 4m));

        put.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var updated = (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single();
        updated.VialId.Should().Be(vial.VialId);
        updated.InitialAmountMg.Should().Be(10m);
        updated.InitialVolumeMl.Should().Be(3m);
        updated.StartedOn.Should().Be(new DateOnly(2025, 4, 1));
        updated.RemainingMg.Should().Be(4m);
    }

    [Fact]
    public async Task StartThenUpdate_SavesTheNote_AndABlankNoteIsNone()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var start = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Semaglutide", 5m, 2m, Started, "From the pharmacy"));
        var vial = (await start.Content.ReadFromJsonAsync<VialRecord>())!;
        vial.Notes.Should().Be("From the pharmacy");
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Notes.Should().Be("From the pharmacy");

        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m, "Second batch"));
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Notes.Should().Be("Second batch");

        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m, " "));
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Notes.Should().BeNull();
    }

    [Fact]
    public async Task StartThenUpdate_SavesTheDescription_AndABlankDescriptionIsNone()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var start = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Semaglutide", 5m, 2m, Started, Description: "Blue Pep Pen"));
        var vial = (await start.Content.ReadFromJsonAsync<VialRecord>())!;
        vial.Description.Should().Be("Blue Pep Pen");
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Description.Should().Be("Blue Pep Pen");

        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m, Description: "Red Pep Pen"));
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Description.Should().Be("Red Pep Pen");

        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m, Description: " "));
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Description.Should().BeNull();
    }

    [Fact]
    public async Task StartOrUpdate_WithADescriptionOver200Characters_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        var longDescription = new string('x', 201);

        var start = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Tirzepatide", 5m, 2m, Started, Description: longDescription));
        var put = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m, Description: longDescription));

        start.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Description.Should().BeNull();
    }

    [Fact]
    public async Task StartOrUpdate_WithANoteOver200Characters_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        var longNote = new string('x', 201);

        var start = await client.PostAsJsonAsync("/api/vials", new StartVialRequest("Tirzepatide", 5m, 2m, Started, longNote));
        var put = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, 5m, longNote));

        start.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Notes.Should().BeNull();
    }

    [Fact]
    public async Task SetIneffective_TogglesTheFlagOnActiveAndFinishedVials_AndABlankBodyIsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var missing = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}/ineffective", new { });
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var set = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}/ineffective", new UpdateVialIneffectiveRequest(true));
        set.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Ineffective.Should().BeTrue();

        // Finishing the vial keeps the flag, and it can still be cleared.
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));
        var clear = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}/ineffective", new UpdateVialIneffectiveRequest(false));
        clear.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<List<VialHistoryRecord>>("/api/vials/history"))!.Single().Vial.Ineffective.Should().BeFalse();
    }

    [Fact]
    public async Task SetIneffective_OnAnotherUsersVial_ReturnsNotFoundAndLeavesItUnchanged()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        var vial = await StartAsync(alice, "Semaglutide", 5m);

        var response = await bob.PutAsJsonAsync($"/api/vials/{vial.VialId}/ineffective", new UpdateVialIneffectiveRequest(true));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().Ineffective.Should().BeFalse();
    }

    [Fact]
    public async Task Start_ANewVialIsFull()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var vial = await StartAsync(client, "Semaglutide", 5m);

        vial.RemainingMg.Should().Be(5m);
    }

    [Fact]
    public async Task Update_CorrectingTheContents_LeavesTheRemainingAmountAsSent()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1m));

        // The remaining amount (4 mg) is sent back unchanged while the initial amount is corrected.
        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(10m, 2m, Started, 4m));

        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().RemainingMg.Should().Be(4m);
    }

    [Fact]
    public async Task Update_WithANegativeOrMissingRemainingAmount_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var negative = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(5m, 2m, Started, -1m));
        var missing = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new { initialAmountMg = 5m, initialVolumeMl = 2m, startedOn = Started });

        negative.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().RemainingMg.Should().Be(5m);
    }

    [Fact]
    public async Task SavingADose_DrawsItFromTheActiveVial()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1.25m));
        await client.PostAsJsonAsync("/api/dose", DoseOf("semaglutide", 0.5m));

        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().RemainingMg.Should().Be(3.25m);
        var doses = await client.GetFromJsonAsync<DosesCollection>("/api/doses");
        doses!.DoseRecords.Should().HaveCount(2).And.OnlyContain(d => d.VialId == vial.VialId);
    }

    [Fact]
    public async Task SavingADose_CanTakeTheRemainingAmountBelowZero()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await StartAsync(client, "Semaglutide", 1m);

        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1.5m));

        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().RemainingMg.Should().Be(-0.5m);
    }

    [Fact]
    public async Task SavingADose_WithNoActiveVial_LinksNoVial_AndLeavesOtherVialsAlone()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var finished = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync($"/api/vials/{finished.VialId}/finish", new FinishVialRequest(Finished));
        await StartAsync(client, "Tirzepatide", 10m);

        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1m));

        var doses = await client.GetFromJsonAsync<DosesCollection>("/api/doses");
        doses!.DoseRecords.Should().ContainSingle().Which.VialId.Should().BeNull();
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().Contain(v => v.VialId == finished.VialId && v.RemainingMg == 5m);
        backup.Vials.Should().Contain(v => v.MedicationName == "Tirzepatide" && v.RemainingMg == 10m);
    }

    [Fact]
    public async Task DeletingADose_PutsItBackIntoTheVial_WhileTheVialIsActive()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1m));
        var dose = (await client.GetFromJsonAsync<DosesCollection>("/api/doses"))!.DoseRecords.Single();

        await client.DeleteAsync($"/api/dose/{dose.DoseId}");
        // Deleting it again changes nothing: the dose is already gone.
        await client.DeleteAsync($"/api/dose/{dose.DoseId}");

        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().RemainingMg.Should().Be(5m);
    }

    [Fact]
    public async Task DeletingADose_FromAFinishedVial_PutsItBack()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1m));
        var dose = (await client.GetFromJsonAsync<DosesCollection>("/api/doses"))!.DoseRecords.Single();
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        await client.DeleteAsync($"/api/dose/{dose.DoseId}");

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().ContainSingle().Which.RemainingMg.Should().Be(5m);
    }

    [Fact]
    public async Task Update_AnotherUsersVial_ReturnsNotFoundAndChangesNothing()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        var vial = await StartAsync(alice, "Semaglutide", 5m);

        var put = await bob.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(10m, 3m, Started, 3m));

        put.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().InitialAmountMg.Should().Be(5m);
    }

    [Fact]
    public async Task Update_WithAnAmountThatIsNotPositive_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var put = await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(0m, 3m, Started, 3m));

        put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Finish_RemovesTheVialFromTheActiveList()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var finish = await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        finish.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().BeEmpty();
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().ContainSingle(v => v.VialId == vial.VialId && v.FinishedOn == Finished);
    }

    [Fact]
    public async Task Finish_OnTheDayItWasStarted_IsAllowed()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var finish = await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Started));

        finish.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Finish_AVialThatIsAlreadyFinished_ReturnsConflict()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        var again = await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Finish_BeforeTheStartDate_ReturnsBadRequestAndLeavesItActive()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var finish = await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Started.AddDays(-1)));

        finish.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().ContainSingle();
    }

    [Fact]
    public async Task Finish_WithoutADate_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var finish = await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new { });

        finish.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Reopen_MakesTheVialActiveAgain_AndLaterDosesDrawFromIt()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1m));
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        var response = await client.PostAsync($"/api/vials/{vial.VialId}/reopen", null);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().ContainSingle()
            .Which.Should().Be(vial with { RemainingMg = 4m });

        await client.PostAsJsonAsync("/api/dose", DoseOf("Semaglutide", 1m));
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))!.Single().RemainingMg.Should().Be(3m);
    }

    [Fact]
    public async Task Reopen_WhileAnotherVialOfTheMedicationIsActive_ReturnsConflictAndChangesNothing()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var finished = await StartAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync($"/api/vials/{finished.VialId}/finish", new FinishVialRequest(Finished));
        var active = await StartAsync(client, "Semaglutide", 10m);

        var response = await client.PostAsync($"/api/vials/{finished.VialId}/reopen", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.GetFromJsonAsync<List<VialRecord>>("/api/vials"))
            .Should().ContainSingle(v => v.VialId == active.VialId);
        var history = await client.GetFromJsonAsync<List<VialHistoryRecord>>("/api/vials/history");
        var unchanged = history!.Single(h => h.Vial.VialId == finished.VialId);
        unchanged.Vial.FinishedOn.Should().Be(Finished);
        unchanged.Events.Select(e => e.EventType).Should().Equal("Started", "Finished");
    }

    [Fact]
    public async Task Reopen_IsNotBlockedByAnotherMedicationsOrUsersActiveVial()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        var vial = await StartAsync(alice, "Semaglutide", 5m);
        await alice.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));
        await StartAsync(alice, "Tirzepatide", 10m);
        await StartAsync(bob, "Semaglutide", 5m);

        var response = await alice.PostAsync($"/api/vials/{vial.VialId}/reopen", null);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Reopen_AVialThatIsNotFinished_ReturnsConflict()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartAsync(client, "Semaglutide", 5m);

        var response = await client.PostAsync($"/api/vials/{vial.VialId}/reopen", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Reopen_AnotherUsersVial_ReturnsNotFoundAndLeavesItFinished()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        var vial = await StartAsync(alice, "Semaglutide", 5m);
        await alice.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        var response = await bob.PostAsync($"/api/vials/{vial.VialId}/reopen", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().BeEmpty();
    }

    [Fact]
    public async Task Finish_AnotherUsersVial_ReturnsNotFoundAndLeavesItActive()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        var vial = await StartAsync(alice, "Semaglutide", 5m);

        var finish = await bob.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(Finished));

        finish.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetFromJsonAsync<List<VialRecord>>("/api/vials")).Should().ContainSingle();
    }

    private static CreateDoseRequest DoseOf(string medicationName, decimal amountMg) =>
        new(new DateTime(2025, 4, 1, 8, 0, 0, DateTimeKind.Utc), medicationName, amountMg);

    private static async Task<VialRecord> StartAsync(HttpClient client, string medicationName, decimal amountMg)
    {
        var response = await client.PostAsJsonAsync("/api/vials", new StartVialRequest(medicationName, amountMg, 2m, Started));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<VialRecord>())!;
    }
}
