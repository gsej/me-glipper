using Api.Controllers.Models;
using Api.DataAccess;
using Api.Filters;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/backup")]
[ServiceFilter(typeof(ApiKeyAuthFilter))]
// A backup is every user's data and a restore replaces it, so both are admin-only.
[ServiceFilter(typeof(AdminFilter))]
public class BackupController : ControllerBase
{
    private readonly UserRepository _userRepository;
    private readonly DoseRepository _doseRepository;
    private readonly MedicationRepository _medicationRepository;
    private readonly VialRepository _vialRepository;
    private readonly VialEventRepository _vialEventRepository;
    private readonly UserMedicationRepository _userMedicationRepository;
    private readonly PushSubscriptionRepository _pushSubscriptionRepository;

    public BackupController(
        UserRepository userRepository,
        DoseRepository doseRepository,
        MedicationRepository medicationRepository,
        VialRepository vialRepository,
        VialEventRepository vialEventRepository,
        UserMedicationRepository userMedicationRepository,
        PushSubscriptionRepository pushSubscriptionRepository)
    {
        _vialEventRepository = vialEventRepository;
        _userRepository = userRepository;
        _doseRepository = doseRepository;
        _medicationRepository = medicationRepository;
        _vialRepository = vialRepository;
        _userMedicationRepository = userMedicationRepository;
        _pushSubscriptionRepository = pushSubscriptionRepository;
    }

    [HttpGet]
    public async Task<Backup> GetBackup()
    {
        var users = (await _userRepository.GetAllAsync())
            .Select(entity => new User(entity.UserId, entity.IsAdmin, entity.ReminderTime, entity.OidcSubject));

        var doseRecords = (await _doseRepository.GetAllAsync())
            .Select(entity => new DoseRecord(
                entity.DoseId,
                entity.UserId,
                entity.TakenAt,
                entity.MedicationName,
                entity.DoseAmountMg,
                entity.Deleted,
                entity.Notes,
                entity.VialId))
            .OrderBy(record => record.TakenAt);

        var vials = (await _vialRepository.GetAllAsync())
            .Select(VialsController.ToRecord);

        var userMedications = (await _userMedicationRepository.GetAllAsync())
            .Select(entity => new UserMedicationRecord(
                entity.UserId, entity.MedicationName, entity.DosingIntervalDays, entity.PausedAt));

        var vialEvents = (await _vialEventRepository.GetAllAsync())
            .Select(VialsController.ToRecord);

        var manages = await _userRepository.GetManagesAsync();

        return new Backup(users, doseRecords, vials, userMedications, vialEvents, manages);
    }

    [HttpPost("restore")]
    public async Task<IActionResult> Restore([FromBody] Backup? backup)
    {
        // A restore is a full snapshot, so users and doses are required. Vials and medication
        // settings are optional so backups taken before they existed still restore (with none).
        if (backup?.Users == null || backup.DoseRecords == null)
            return BadRequest("No records provided");

        var vials = backup.Vials ?? [];
        var userMedications = backup.UserMedications ?? [];
        var vialEvents = backup.VialEvents ?? [];

        // Backups name each dose's, vial's and setting's medication; resolve the names to ids before
        // wiping anything, so a backup with an unknown medication leaves the database untouched.
        var medicationIds = (await _medicationRepository.GetAllAsync())
            .ToDictionary(m => m.Name, m => m.MedicationId, StringComparer.OrdinalIgnoreCase);
        var unknown = backup.DoseRecords
            .Select(d => d.MedicationName)
            .Concat(vials.Select(v => v.MedicationName))
            .Concat(userMedications.Select(s => s.MedicationName))
            .Where(name => !medicationIds.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (unknown.Count > 0)
            return BadRequest($"Unknown medication(s): {string.Join(", ", unknown)}.");

        // Likewise, every vial a dose was drawn from must be in the backup.
        var vialIds = vials.Select(v => v.VialId).ToHashSet();
        var missingVials = backup.DoseRecords
            .Where(d => d.VialId is { } vialId && !vialIds.Contains(vialId))
            .Select(d => d.VialId!.Value)
            .Distinct()
            .ToList();
        if (missingVials.Count > 0)
            return BadRequest($"Doses refer to vial(s) not in the backup: {string.Join(", ", missingVials)}.");

        // And every vial and dose an event refers to.
        var doseIds = backup.DoseRecords.Select(d => d.DoseId).ToHashSet();
        var danglingEvents = vialEvents
            .Where(e => !vialIds.Contains(e.VialId) || (e.DoseId is { } doseId && !doseIds.Contains(doseId)))
            .Select(e => e.VialEventId)
            .ToList();
        if (danglingEvents.Count > 0)
            return BadRequest($"Vial events refer to vials or doses not in the backup: {string.Join(", ", danglingEvents)}.");

        // Backups from before admins existed have no isAdmin; those users keep their current flag.
        var currentUsers = (await _userRepository.GetAllAsync()).ToDictionary(entity => entity.UserId);
        // The same goes for the link to their Keycloak user, unless the backup gives that to someone else.
        var backupSubjects = backup.Users.Select(user => user.oidcSubject).ToHashSet();
        // Likewise, a backup from before "manages" existed keeps the current relationships.
        var manages = backup.Manages ?? await _userRepository.GetManagesAsync();
        // Push subscriptions are per device and not in backups, and deleting the users below
        // cascades to them, so keep the current ones and put back those of restored users.
        var pushSubscriptions = await _pushSubscriptionRepository.GetAllAsync();

        // Wipe everything, then re-insert users before their dependent records. Vial events refer
        // to vials and doses, and doses to vials, so they are deleted in that order and inserted
        // in the reverse.
        await _vialEventRepository.DeleteAllAsync();
        await _userRepository.DeleteAllManagesAsync();
        foreach (var entity in await _userMedicationRepository.GetAllAsync())
        {
            await _userMedicationRepository.HardDeleteAsync(entity);
        }
        foreach (var entity in await _doseRepository.GetAllAsync())
        {
            await _doseRepository.HardDeleteAsync(entity);
        }
        foreach (var entity in await _vialRepository.GetAllAsync())
        {
            await _vialRepository.HardDeleteAsync(entity);
        }
        foreach (var entity in await _userRepository.GetAllAsync())
        {
            await _userRepository.HardDeleteAsync(entity);
        }

        foreach (var user in backup.Users)
        {
            var current = currentUsers.GetValueOrDefault(user.UserId);
            var isAdmin = user.isAdmin ?? current?.IsAdmin ?? false;
            var subject = user.oidcSubject
                          ?? (backupSubjects.Contains(current?.OidcSubject) ? null : current?.OidcSubject);
            // An unreadable reminder time falls back to the default rather than failing the restore.
            var reminderTime = Push.ReminderSettings.TryParseTime(user.ReminderTime, out var time)
                ? Push.ReminderSettings.FormatTime(time)
                : null;
            await _userRepository.AddAsync(new UserEntity(user.UserId, isAdmin, subject) { ReminderTime = reminderTime });
        }
        // Only relationships between users in the restored set; a self-relationship is meaningless.
        var restoredUserIds = backup.Users.Select(user => user.UserId).ToHashSet();
        foreach (var pair in manages.Where(pair =>
                     pair.ManagerUserId != pair.ManagedUserId
                     && restoredUserIds.Contains(pair.ManagerUserId)
                     && restoredUserIds.Contains(pair.ManagedUserId)))
        {
            await _userRepository.AddManagesAsync(pair.ManagerUserId, pair.ManagedUserId);
        }
        foreach (var subscription in pushSubscriptions.Where(s => restoredUserIds.Contains(s.UserId)))
        {
            await _pushSubscriptionRepository.UpsertAsync(subscription);
        }
        foreach (var vial in vials)
        {
            // Backups taken before vial history have no FinishedOn, so their vials come back active;
            // those taken before remaining amounts have no RemainingMg, so they come back full.
            await _vialRepository.AddAsync(new VialEntity(
                vial.VialId == Guid.Empty ? Guid.NewGuid() : vial.VialId,
                vial.UserId,
                medicationIds[vial.MedicationName],
                vial.InitialAmountMg,
                vial.InitialVolumeMl,
                vial.StartedOn,
                vial.FinishedOn,
                vial.RemainingMg,
                vial.Notes,
                vial.Description,
                vial.Ineffective));
        }
        foreach (var doseRecord in backup.DoseRecords)
        {
            await _doseRepository.AddAsync(new DoseEntity(
                doseRecord.DoseId == Guid.Empty ? Guid.NewGuid() : doseRecord.DoseId,
                doseRecord.UserId,
                doseRecord.TakenAt,
                medicationIds[doseRecord.MedicationName],
                doseRecord.DoseAmountMg,
                doseRecord.Deleted,
                doseRecord.Notes,
                doseRecord.VialId));
        }
        foreach (var vialEvent in vialEvents)
        {
            await _vialEventRepository.AddAsync(new VialEventEntity
            {
                VialEventId = vialEvent.VialEventId,
                VialId = vialEvent.VialId,
                EventType = vialEvent.EventType,
                OccurredAt = vialEvent.OccurredAt,
                DoseId = vialEvent.DoseId,
                AmountMg = vialEvent.AmountMg,
                InitialAmountMg = vialEvent.InitialAmountMg,
                InitialVolumeMl = vialEvent.InitialVolumeMl,
                StartedOn = vialEvent.StartedOn,
                Notes = vialEvent.Notes,
                Description = vialEvent.Description,
                FinishedOn = vialEvent.FinishedOn,
            });
        }
        foreach (var setting in userMedications)
        {
            await _userMedicationRepository.UpsertAsync(new UserMedicationEntity(
                setting.UserId,
                medicationIds[setting.MedicationName],
                setting.DosingIntervalDays)
            {
                PausedAt = setting.PausedAt,
            });
        }

        return Ok();
    }
}
