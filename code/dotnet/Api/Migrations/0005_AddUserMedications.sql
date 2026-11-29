-- Per-user settings for a medication. A null DosingIntervalDays means the user has chosen
-- the medication's default dosing interval; otherwise it is their override in whole days.
-- The composite primary key ensures there is at most one row per user and medication.

CREATE TABLE UserMedications (
    UserId TEXT NOT NULL,
    MedicationId INTEGER NOT NULL REFERENCES Medications (MedicationId),
    DosingIntervalDays INTEGER NULL,
    PRIMARY KEY (UserId, MedicationId)
);
