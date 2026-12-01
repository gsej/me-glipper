-- Vial history: a user may have many vials of a medication over time, but at most one active
-- (unfinished) one. FinishedOn is the calendar date the vial was finished (yyyy-MM-dd), or
-- NULL while it is active.
-- SQLite cannot drop the old UNIQUE (UserId, MedicationId) constraint in place, so the table
-- is rebuilt. Existing vials are kept, all active. Nothing refers to Vials, so dropping and
-- renaming it is safe.

CREATE TABLE Vials_new (
    VialId TEXT NOT NULL PRIMARY KEY,
    UserId TEXT NOT NULL,
    MedicationId INTEGER NOT NULL REFERENCES Medications (MedicationId),
    InitialAmountMg TEXT NOT NULL,
    InitialVolumeMl TEXT NOT NULL,
    StartedOn TEXT NOT NULL,
    FinishedOn TEXT NULL
);

INSERT INTO Vials_new (VialId, UserId, MedicationId, InitialAmountMg, InitialVolumeMl, StartedOn, FinishedOn)
SELECT VialId, UserId, MedicationId, InitialAmountMg, InitialVolumeMl, StartedOn, NULL
FROM Vials;

DROP TABLE Vials;

ALTER TABLE Vials_new RENAME TO Vials;

-- At most one active vial per user and medication.
CREATE UNIQUE INDEX IX_Vials_OneActivePerUserMedication
    ON Vials (UserId, MedicationId)
    WHERE FinishedOn IS NULL;
