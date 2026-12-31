using System.Net;
using System.Net.Http.Json;
using Api.Controllers.Models;
using AwesomeAssertions;

namespace Tests.Integration;

public class BackupApiTests : IDisposable
{
    private readonly ApiTestFactory _factory = new();
    private static readonly DateOnly Started = new(2025, 3, 14);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Backup_ForANonAdmin_IsForbidden()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.BobKey);

        var response = await client.GetAsync("/api/backup");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Restore_ForANonAdmin_IsForbiddenAndChangesNothing()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await alice.PostAsJsonAsync("/api/dose", new CreateDoseRequest(new DateTime(2025, 1, 15), "Semaglutide", 1.0m));

        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        var response = await bob.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.BobUserId) },
            Array.Empty<DoseRecord>()));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var backup = await alice.GetFromJsonAsync<Backup>("/api/backup");
        backup!.DoseRecords!.Should().ContainSingle();
    }

    [Fact]
    public async Task Restore_WithNullBody_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PostAsJsonAsync<Backup?>("/api/backup/restore", null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Restore_WithMissingSection_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        // Doses present but users omitted: a restore must carry both sections.
        var response = await client.PostAsJsonAsync("/api/backup/restore",
            new Backup(null, new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 1), "Semaglutide", 1.0m, false),
            }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Restore_ReplacesAllUsersAndDoses()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var original = new Backup(
            new[] { new User(ApiTestFactory.AliceUserId), new User(ApiTestFactory.BobUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 1), "Semaglutide", 1.0m, false),
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 2), "Semaglutide", 1.0m, false),
            });
        await client.PostAsJsonAsync("/api/backup/restore", original);

        var replacement = new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 2, 1), "Tirzepatide", 2.5m, false),
            });
        await client.PostAsJsonAsync("/api/backup/restore", replacement);

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");

        var users = backup!.Users!.ToList();
        users.Should().ContainSingle();
        users[0].UserId.Should().Be(ApiTestFactory.AliceUserId);

        var records = backup.DoseRecords!.ToList();
        records.Should().ContainSingle();
        records[0].MedicationName.Should().Be("Tirzepatide");
        records[0].DoseAmountMg.Should().Be(2.5m);
    }

    [Fact]
    public async Task Restore_RoundTripsNotes()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 1), "Semaglutide", 1.0m, false, "first dose"),
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 2), "Semaglutide", 1.0m, false),
            }));

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");

        var records = backup!.DoseRecords!.OrderBy(r => r.TakenAt).ToList();
        records.Should().HaveCount(2);
        records[0].Notes.Should().Be("first dose");
        records[1].Notes.Should().BeNull();
    }

    [Fact]
    public async Task Backup_IncludesSoftDeletedDoses()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 1), "Semaglutide", 1.0m, false),
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 2), "Semaglutide", 1.0m, true),
            }));

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");

        backup!.DoseRecords!.Should().HaveCount(2);
        backup.DoseRecords!.Should().Contain(r => r.Deleted);
    }

    [Fact]
    public async Task Restore_WithAnUnknownMedication_ReturnsBadRequestAndKeepsTheExistingData()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 1), "Semaglutide", 1.0m, false),
            }));

        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 2, 1), "Tirzepatide", 2.5m, false),
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 2, 2), "Ozempic", 1.0m, false),
            }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Ozempic");
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.DoseRecords!.Should().ContainSingle(r => r.MedicationName == "Semaglutide");
    }

    [Fact]
    public async Task BackupThenRestore_RoundTripsVials()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        // Alice has a finished vial of Semaglutide and an active one; Bob has an active Tirzepatide.
        var finished = await StartVialAsync(alice, "Semaglutide", 5m);
        await alice.PostAsJsonAsync($"/api/vials/{finished.VialId}/finish", new FinishVialRequest(new DateOnly(2025, 4, 1)));
        var active = await StartVialAsync(alice, "Semaglutide", 6m);
        await alice.PutAsJsonAsync($"/api/vials/{active.VialId}", new UpdateVialRequest(6m, 2m, Started, 6m, "From the pharmacy", "Blue Pep Pen"));
        await alice.PutAsJsonAsync($"/api/vials/{active.VialId}/ineffective", new UpdateVialIneffectiveRequest(true));
        await StartVialAsync(bob, "Tirzepatide", 10m);
        var backup = await alice.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().HaveCount(3);
        backup.Vials.Should().ContainSingle(v => v.FinishedOn == new DateOnly(2025, 4, 1));
        backup.Vials.Should().ContainSingle(v => v.Notes == "From the pharmacy" && v.Description == "Blue Pep Pen" && v.Ineffective);

        // Change a vial (and clear the flag), then restore the backup: the vials go back to how they were.
        await alice.PutAsJsonAsync($"/api/vials/{active.VialId}/ineffective", new UpdateVialIneffectiveRequest(false));
        await alice.PutAsJsonAsync($"/api/vials/{active.VialId}", new UpdateVialRequest(20m, 4m, new DateOnly(2025, 4, 1), 3m));
        var restore = await alice.PostAsJsonAsync("/api/backup/restore", backup);

        restore.StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = await alice.GetFromJsonAsync<Backup>("/api/backup");
        restored!.Vials.Should().BeEquivalentTo(backup.Vials);
    }

    [Fact]
    public async Task BackupThenRestore_RoundTripsVialEvents()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartVialAsync(client, "Semaglutide", 5m, "Blue Pep Pen");
        await client.PostAsJsonAsync("/api/dose",
            new CreateDoseRequest(new DateTime(2025, 3, 15, 8, 0, 0, DateTimeKind.Utc), "Semaglutide", 1m));
        await client.PostAsJsonAsync($"/api/vials/{vial.VialId}/finish", new FinishVialRequest(new DateOnly(2025, 4, 1)));
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.VialEvents.Should().HaveCount(3);
        backup.VialEvents.Should().ContainSingle(e => e.EventType == "Started" && e.Description == "Blue Pep Pen");

        // Change the vial (another event), then restore: the history goes back to how it was.
        await client.PutAsJsonAsync($"/api/vials/{vial.VialId}", new UpdateVialRequest(20m, 4m, Started, 3m));
        var restore = await client.PostAsJsonAsync("/api/backup/restore", backup);

        restore.StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = await client.GetFromJsonAsync<Backup>("/api/backup");
        restored!.VialEvents.Should().BeEquivalentTo(backup.VialEvents);
    }

    [Fact]
    public async Task Restore_WithAVialEventForAVialNotInTheBackup_ReturnsBadRequest()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            Array.Empty<DoseRecord>(),
            Array.Empty<VialRecord>(),
            null,
            new[] { new VialEventRecord(1, Guid.NewGuid(), "Started", DateTime.UtcNow) }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task BackupThenRestore_KeepsEachDosesVial_AndDoesNotDrawTheDosesAgain()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var vial = await StartVialAsync(client, "Semaglutide", 5m);
        await client.PostAsJsonAsync("/api/dose",
            new CreateDoseRequest(new DateTime(2025, 4, 1, 8, 0, 0, DateTimeKind.Utc), "Semaglutide", 1m));
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");

        var restore = await client.PostAsJsonAsync("/api/backup/restore", backup);

        restore.StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = await client.GetFromJsonAsync<Backup>("/api/backup");
        restored!.DoseRecords.Should().ContainSingle().Which.VialId.Should().Be(vial.VialId);
        restored.Vials.Should().ContainSingle().Which.RemainingMg.Should().Be(4m);
    }

    [Fact]
    public async Task Restore_OfAVialWithoutARemainingAmount_RestoresItFull()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        // As taken before remaining amounts existed: no RemainingMg.
        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            Array.Empty<DoseRecord>(),
            new[] { new VialRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, "Semaglutide", 5m, 2m, Started) }));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().ContainSingle().Which.RemainingMg.Should().Be(5m);
    }

    [Fact]
    public async Task Restore_WithADoseFromAVialNotInTheBackup_ReturnsBadRequestAndKeepsTheExistingData()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await StartVialAsync(client, "Semaglutide", 5m);

        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 1), "Semaglutide", 1.0m, false,
                    VialId: Guid.NewGuid()),
            },
            Array.Empty<VialRecord>()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().ContainSingle(v => v.MedicationName == "Semaglutide");
    }

    [Fact]
    public async Task BackupThenRestore_RoundTripsUserMedicationSettingsIncludingNull()
    {
        var alice = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        var bob = _factory.CreateClientWithKey(ApiTestFactory.BobKey);
        await alice.PutAsJsonAsync(
            $"/api/users/{ApiTestFactory.AliceUserId}/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(10));
        await bob.PutAsync("/api/medications/Tirzepatide/pause", null);
        await alice.PutAsJsonAsync(
            $"/api/users/{ApiTestFactory.BobUserId}/medications/Tirzepatide/dosing-interval",
            new UpdateDosingIntervalRequest(null));
        var backup = await alice.GetFromJsonAsync<Backup>("/api/backup");
        backup!.UserMedications.Should().HaveCount(2);
        backup.UserMedications.Should().Contain(s => s.UserId == ApiTestFactory.BobUserId && s.PausedAt != null);

        await alice.PutAsJsonAsync(
            $"/api/users/{ApiTestFactory.AliceUserId}/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(14));
        var restore = await alice.PostAsJsonAsync("/api/backup/restore", backup);

        restore.StatusCode.Should().Be(HttpStatusCode.OK);
        var restored = await alice.GetFromJsonAsync<Backup>("/api/backup");
        restored!.UserMedications.Should().BeEquivalentTo(backup.UserMedications);
        restored.UserMedications.Should().Contain(s =>
            s.UserId == ApiTestFactory.BobUserId && s.DosingIntervalDays == null);
    }

    [Fact]
    public async Task Restore_OfABackupWithoutUserMedications_SucceedsAndLeavesNoSettings()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsJsonAsync(
            $"/api/users/{ApiTestFactory.AliceUserId}/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(10));

        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            Array.Empty<DoseRecord>()));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.UserMedications.Should().BeEmpty();
    }

    [Fact]
    public async Task Restore_WithASettingForAnUnknownMedication_ReturnsBadRequestAndKeepsTheExistingData()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PutAsJsonAsync(
            $"/api/users/{ApiTestFactory.AliceUserId}/medications/Semaglutide/dosing-interval", new UpdateDosingIntervalRequest(10));

        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            Array.Empty<DoseRecord>(),
            UserMedications: new[]
            {
                new UserMedicationRecord(ApiTestFactory.AliceUserId, "Ozempic", 10),
            }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Ozempic");
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.UserMedications.Should().ContainSingle(s => s.MedicationName == "Semaglutide");
    }

    [Fact]
    public async Task Restore_OfABackupWithoutVials_SucceedsAndLeavesNoVials()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await StartVialAsync(client, "Semaglutide", 5m);

        // As taken before vials existed: no vials section at all.
        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            new[]
            {
                new DoseRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, new DateTime(2025, 1, 1), "Semaglutide", 1.0m, false),
            }));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().BeEmpty();
        backup.DoseRecords.Should().ContainSingle();
    }

    [Fact]
    public async Task Restore_WithAVialOfAnUnknownMedication_ReturnsBadRequestAndKeepsTheExistingData()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await StartVialAsync(client, "Semaglutide", 5m);

        var response = await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) },
            Array.Empty<DoseRecord>(),
            new[] { new VialRecord(Guid.NewGuid(), ApiTestFactory.AliceUserId, "Ozempic", 5m, 2m, Started) }));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Ozempic");
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Vials.Should().ContainSingle(v => v.MedicationName == "Semaglutide");
    }

    private static async Task<VialRecord> StartVialAsync(
        HttpClient client, string medicationName, decimal amountMg, string? description = null)
    {
        var response = await client.PostAsJsonAsync("/api/vials", new StartVialRequest(medicationName, amountMg, 2m, Started, Description: description));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<VialRecord>())!;
    }
    [Fact]
    public async Task Restore_RoundTripsAdminFlags()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId, true), new User(ApiTestFactory.BobUserId, true) },
            Array.Empty<DoseRecord>()));

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");

        backup!.Users!.Should().OnlyContain(u => u.isAdmin == true);
    }

    [Fact]
    public async Task Restore_OfABackupWithoutAdminFlags_KeepsCurrentFlags()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        // alice is admin (Admin:InitialUser). A backup from before admins has no isAdmin.
        await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId), new User(ApiTestFactory.BobUserId) },
            Array.Empty<DoseRecord>()));

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");

        var users = backup!.Users!.ToDictionary(u => u.UserId);
        users[ApiTestFactory.AliceUserId].isAdmin.Should().BeTrue();
        users[ApiTestFactory.BobUserId].isAdmin.Should().BeFalse();
    }

    private static readonly User[] AliceAndBob =
        { new(ApiTestFactory.AliceUserId), new(ApiTestFactory.BobUserId) };

    [Fact]
    public async Task Restore_RoundTripsManages()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            AliceAndBob, Array.Empty<DoseRecord>(),
            Manages: new[] { new ManagesRecord(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId) }));

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");

        backup!.Manages.Should().Equal(new ManagesRecord(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId));
    }

    [Fact]
    public async Task Restore_ReplacesManages()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PostAsJsonAsync("/api/backup/restore", new Backup(AliceAndBob, Array.Empty<DoseRecord>(),
            Manages: new[] { new ManagesRecord(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId) }));

        await client.PostAsJsonAsync("/api/backup/restore", new Backup(AliceAndBob, Array.Empty<DoseRecord>(),
            Manages: Array.Empty<ManagesRecord>()));

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Manages.Should().BeEmpty();
    }

    [Fact]
    public async Task Restore_OfABackupWithoutManages_KeepsCurrentRelationships()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);
        await client.PostAsJsonAsync("/api/backup/restore", new Backup(AliceAndBob, Array.Empty<DoseRecord>(),
            Manages: new[] { new ManagesRecord(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId) }));

        // Raw JSON in the pre-"manages" shape: no manages property at all.
        var json = $$"""
            {
              "users": [ { "userId": "{{ApiTestFactory.AliceUserId}}" }, { "userId": "{{ApiTestFactory.BobUserId}}" } ],
              "doseRecords": []
            }
            """;
        var response = await client.PostAsync("/api/backup/restore",
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Manages.Should().Equal(new ManagesRecord(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId));
    }

    [Fact]
    public async Task Restore_DropsManagesForUsersNotInTheBackup()
    {
        var client = _factory.CreateClientWithKey(ApiTestFactory.AliceKey);

        await client.PostAsJsonAsync("/api/backup/restore", new Backup(
            new[] { new User(ApiTestFactory.AliceUserId) }, Array.Empty<DoseRecord>(),
            Manages: new[] { new ManagesRecord(ApiTestFactory.AliceUserId, ApiTestFactory.BobUserId) }));

        var backup = await client.GetFromJsonAsync<Backup>("/api/backup");
        backup!.Manages.Should().BeEmpty();
    }
}
