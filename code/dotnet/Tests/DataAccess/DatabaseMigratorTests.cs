using Api.DataAccess;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;

namespace Tests.DataAccess;

public class DatabaseMigratorTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"migrator-tests-{Guid.NewGuid():N}.db");
    private string ConnectionString => $"Data Source={_dbPath};Pooling=False";

    public void Dispose()
    {
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }

    [Fact]
    public void Migrate_OnANewDatabase_CreatesTheTablesAndRecordsTheScripts()
    {
        DatabaseMigrator.Migrate(ConnectionString);

        TableNames().Should().Contain(new[] { "Doses", "Users", "Medications", "Vials", "UserMedications", "VialEvents", "Manages", "PushSubscriptions", "SchemaVersions" });
        AppliedScripts().Select(Path.GetFileNameWithoutExtension).Should().Equal(
            "Api.Migrations.0001_InitialSchema",
            "Api.Migrations.0002_AddMedications",
            "Api.Migrations.0003_DosesReferenceMedicationsById",
            "Api.Migrations.0004_AddVials",
            "Api.Migrations.0005_AddUserMedications",
            "Api.Migrations.0006_VialHistory",
            "Api.Migrations.0007_VialRemainingAndDoseVial",
            "Api.Migrations.0008_AddUserMedicationPausedAt",
            "Api.Migrations.0009_AddVialNotes",
            "Api.Migrations.0010_AddVialEvents",
            "Api.Migrations.0011_AddUserIsAdmin",
            "Api.Migrations.0012_AddManages",
            "Api.Migrations.0013_AddPushSubscriptions",
            "Api.Migrations.0014_AddUserReminders",
            "Api.Migrations.0015_AddUserOidcSubject",
            "Api.Migrations.0016_AddVialDescription",
            "Api.Migrations.0017_AddVialIneffective");
    }

    [Fact]
    public void Migrate_RunTwice_AppliesEachScriptOnce()
    {
        DatabaseMigrator.Migrate(ConnectionString);
        var afterFirst = AppliedScripts();

        DatabaseMigrator.Migrate(ConnectionString);

        AppliedScripts().Should().Equal(afterFirst);
    }

    [Fact]
    public void Migrate_0011_LeavesExistingUsersAsNonAdmins()
    {
        CreatePreDbUpDatabase("");

        DatabaseMigrator.Migrate(ConnectionString);

        Strings("SELECT UserId || ':' || IsAdmin FROM Users").Should().Equal("alice:0");
    }

    [Fact]
    public void Migrate_OnADatabaseCreatedBeforeDbUp_KeepsItsData_AndLinksDosesByMedicationId()
    {
        CreatePreDbUpDatabase("""
            INSERT INTO Doses (DoseId, UserId, TakenAt, MedicationName, DoseAmountMg, Notes) VALUES
                ('d1', 'alice', '2025-01-01T00:00:00.0000000Z', 'Semaglutide', '1.0', 'first'),
                ('d2', 'alice', '2025-01-02T00:00:00.0000000Z', 'tirzepatide', '2.5', NULL),
                ('d3', 'alice', '2025-01-03T00:00:00.0000000Z', 'RETATRUTIDE', '4', NULL);
            """);

        DatabaseMigrator.Migrate(ConnectionString);

        Scalar("SELECT COUNT(*) FROM Users").Should().Be(1);
        Strings("SELECT DoseId || ':' || MedicationId || ':' || DoseAmountMg || ':' || IFNULL(Notes, '') FROM Doses ORDER BY DoseId")
            .Should().Equal("d1:1:1.0:first", "d2:2:2.5:", "d3:3:4:");
        Strings("SELECT name FROM pragma_table_info('Doses')").Should().NotContain("MedicationName");
    }

    [Fact]
    public void Migrate_WithADoseForAnUnknownMedication_FailsAndLeavesTheDosesAsTheyWere()
    {
        CreatePreDbUpDatabase("""
            INSERT INTO Doses (DoseId, UserId, TakenAt, MedicationName, DoseAmountMg) VALUES
                ('d1', 'alice', '2025-01-01T00:00:00.0000000Z', 'Semaglutide', '1.0'),
                ('d2', 'alice', '2025-01-02T00:00:00.0000000Z', 'Ozempic', '1.0');
            """);

        var act = () => DatabaseMigrator.Migrate(ConnectionString);

        act.Should().Throw<InvalidOperationException>().WithMessage("*0003_DosesReferenceMedicationsById*");
        Strings("SELECT MedicationName FROM Doses ORDER BY DoseId").Should().Equal("Semaglutide", "Ozempic");
        AppliedScripts().Should().NotContain(s => s.Contains("0003"));
    }

    [Fact]
    public void Migrate_OnADatabaseWithAVialFromBefore0006_KeepsItAsAnActiveVial_AndAllowsOnlyOneActive()
    {
        // Bring a database to the schema before 0006: migrate fully, then put back the old
        // Vials table (with a vial) and forget 0006, so the next migration runs it again.
        DatabaseMigrator.Migrate(ConnectionString);
        Execute("""
            DROP TABLE Vials;
            CREATE TABLE Vials (
                VialId TEXT NOT NULL PRIMARY KEY,
                UserId TEXT NOT NULL,
                MedicationId INTEGER NOT NULL REFERENCES Medications (MedicationId),
                InitialAmountMg TEXT NOT NULL,
                InitialVolumeMl TEXT NOT NULL,
                StartedOn TEXT NOT NULL,
                UNIQUE (UserId, MedicationId)
            );
            INSERT INTO Vials VALUES ('v1', 'alice', 1, '5', '2', '2025-03-14');
            DELETE FROM SchemaVersions WHERE ScriptName LIKE '%0006_VialHistory%';
            """);

        DatabaseMigrator.Migrate(ConnectionString);

        Strings("SELECT VialId || ':' || InitialAmountMg || ':' || StartedOn || ':' || IFNULL(FinishedOn, 'active') FROM Vials")
            .Should().Equal("v1:5:2025-03-14:active");
        // A finished vial of the same medication is fine; a second active one is not.
        Execute("INSERT INTO Vials VALUES ('v0', 'alice', 1, '5', '2', '2025-02-14', '2025-03-14')");
        var secondActive = () => Execute("INSERT INTO Vials VALUES ('v2', 'alice', 1, '5', '2', '2025-04-11', NULL)");
        secondActive.Should().Throw<SqliteException>();
    }

    [Fact]
    public void Migrate_0007_FillsEachVialsRemainingAmount_AndLeavesExistingDosesWithoutAVial()
    {
        // Bring a database to the schema before 0007: migrate fully, then remove what 0007 added
        // (Doses is rebuilt as 0003 left it, since a referencing column can't be dropped) and
        // forget 0007, so the next migration runs it again. 0009's Vials.Notes and 0016's
        // Description and 0017's Ineffective columns come after RemainingMg, so they are dropped
        // and those forgotten too.
        DatabaseMigrator.Migrate(ConnectionString);
        Execute("""
            DROP TABLE Doses;
            CREATE TABLE Doses (
                DoseId TEXT NOT NULL PRIMARY KEY,
                UserId TEXT NOT NULL,
                TakenAt TEXT NOT NULL,
                MedicationId INTEGER NOT NULL REFERENCES Medications (MedicationId),
                DoseAmountMg TEXT NOT NULL,
                Deleted INTEGER NOT NULL DEFAULT 0,
                Notes TEXT
            );
            ALTER TABLE VialEvents DROP COLUMN Description;
            ALTER TABLE Vials DROP COLUMN Ineffective;
            ALTER TABLE Vials DROP COLUMN Description;
            ALTER TABLE Vials DROP COLUMN Notes;
            ALTER TABLE Vials DROP COLUMN RemainingMg;
            INSERT INTO Vials VALUES ('v1', 'alice', 1, '5.5', '2', '2025-03-14', NULL);
            INSERT INTO Doses VALUES ('d1', 'alice', '2025-03-15T08:00:00.0000000Z', 1, '1', 0, NULL);
            DELETE FROM SchemaVersions WHERE ScriptName LIKE '%0007_VialRemainingAndDoseVial%'
                OR ScriptName LIKE '%0009_AddVialNotes%'
                OR ScriptName LIKE '%0016_AddVialDescription%'
                OR ScriptName LIKE '%0017_AddVialIneffective%';
            """);

        DatabaseMigrator.Migrate(ConnectionString);

        Strings("SELECT VialId || ':' || RemainingMg FROM Vials").Should().Equal("v1:5.5");
        Strings("SELECT DoseId || ':' || IFNULL(VialId, 'none') FROM Doses").Should().Equal("d1:none");
        // Doses.VialId must name a real vial.
        var unknownVial = () => ExecuteWithForeignKeys(
            "INSERT INTO Doses VALUES ('d2', 'alice', '2025-03-16T08:00:00.0000000Z', 1, '1', 0, NULL, 'nope')");
        unknownVial.Should().Throw<SqliteException>();
    }

    [Fact]
    public void Migrate_0010_BackfillsEachVialsStartItsUndeletedDosesAndItsFinish()
    {
        // Bring a database to the schema before 0010: migrate fully, then drop VialEvents, drop
        // 0016's Vials.Description and 0017's Vials.Ineffective and forget 0010, 0016 and 0017, so
        // the next migration runs them again over these vials and doses.
        DatabaseMigrator.Migrate(ConnectionString);
        Execute("""
            DROP TABLE VialEvents;
            ALTER TABLE Vials DROP COLUMN Ineffective;
            ALTER TABLE Vials DROP COLUMN Description;
            INSERT INTO Vials VALUES ('v1', 'alice', 1, '5', '2', '2025-03-14', '2025-04-11', '3', 'From the pharmacy');
            INSERT INTO Vials VALUES ('v2', 'alice', 1, '10', '2', '2025-04-11', NULL, '10', NULL);
            INSERT INTO Doses VALUES ('d1', 'alice', '2025-03-15T08:00:00.0000000Z', 1, '1', 0, NULL, 'v1');
            INSERT INTO Doses VALUES ('d2', 'alice', '2025-03-22T08:00:00.0000000Z', 1, '1', 1, NULL, 'v1');
            INSERT INTO Doses VALUES ('d3', 'alice', '2025-04-11T08:00:00.0000000Z', 1, '1', 0, NULL, 'v1');
            INSERT INTO Doses VALUES ('d4', 'alice', '2025-03-01T08:00:00.0000000Z', 1, '1', 0, NULL, NULL);
            DELETE FROM SchemaVersions WHERE ScriptName LIKE '%0010_AddVialEvents%'
                OR ScriptName LIKE '%0016_AddVialDescription%'
                OR ScriptName LIKE '%0017_AddVialIneffective%';
            """);

        DatabaseMigrator.Migrate(ConnectionString);

        Strings("""
            SELECT VialId || ':' || EventType || ':' || OccurredAt || ':' || IFNULL(DoseId, '-') || ':' ||
                IFNULL(AmountMg, '-')
            FROM VialEvents
            ORDER BY VialId, CASE EventType WHEN 'Started' THEN 0 ELSE 1 END, OccurredAt
            """).Should().Equal(
            "v1:Started:2025-03-14T00:00:00.0000000Z:-:-",
            "v1:DoseDrawn:2025-03-15T08:00:00.0000000Z:d1:1",
            "v1:DoseDrawn:2025-04-11T08:00:00.0000000Z:d3:1",
            "v1:Finished:2025-04-11T23:59:59.9999999Z:-:-",
            "v2:Started:2025-04-11T00:00:00.0000000Z:-:-");
        Strings("SELECT InitialAmountMg || ':' || InitialVolumeMl || ':' || StartedOn || ':' || Notes FROM VialEvents WHERE VialId = 'v1' AND EventType = 'Started'")
            .Should().Equal("5:2:2025-03-14:From the pharmacy");
        Strings("SELECT FinishedOn FROM VialEvents WHERE EventType = 'Finished'").Should().Equal("2025-04-11");
    }

    /// <summary>
    /// The shape databases had before DbUp, when the repositories created their own tables on
    /// startup: the tables and data, but no SchemaVersions.
    /// </summary>
    private void CreatePreDbUpDatabase(string insertDoses) => Execute($"""
        CREATE TABLE Doses (
            DoseId TEXT NOT NULL PRIMARY KEY,
            UserId TEXT NOT NULL,
            TakenAt TEXT NOT NULL,
            MedicationName TEXT NOT NULL,
            DoseAmountMg TEXT NOT NULL,
            Deleted INTEGER NOT NULL DEFAULT 0,
            Notes TEXT
        );
        CREATE TABLE Users (UserId TEXT NOT NULL PRIMARY KEY);
        INSERT INTO Users (UserId) VALUES ('alice');
        {insertDoses}
        """);

    private List<string> TableNames() =>
        Strings("SELECT name FROM sqlite_master WHERE type = 'table'");

    private List<string> AppliedScripts() =>
        Strings("SELECT ScriptName FROM SchemaVersions ORDER BY ScriptName");

    private List<string> Strings(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        var results = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) results.Add(reader.GetString(0));
        return results;
    }

    private long Scalar(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private void ExecuteWithForeignKeys(string sql)
    {
        using var connection = new SqliteConnection(ConnectionStrings.WithForeignKeys(ConnectionString));
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
