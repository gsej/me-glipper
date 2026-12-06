-- A history of each vial: one row per change, written in the same transaction as the change.
-- The Vials row stays the vial's current state. Deleting a dose deletes its DoseDrawn event (the
-- dose is treated as never taken), so how much was left after each event is not stored: it is
-- worked out from the events in order.
--
-- EventType is one of:
--   Started       the vial was started: InitialAmountMg, InitialVolumeMl, StartedOn, Notes
--   DoseDrawn     a dose was drawn from it: DoseId, AmountMg (the dose)
--   RemainingSet  the remaining amount was set by hand: AmountMg (the new remaining amount)
--   Corrected     the contents, start date or note were corrected: InitialAmountMg,
--                 InitialVolumeMl, StartedOn, Notes (the values after the correction)
--   Finished      the vial was marked finished: FinishedOn
--
-- OccurredAt is UTC (ISO 8601 round-trip text): the dose's taken-at time for DoseDrawn, else
-- when the change was recorded. Amounts are invariant-culture text, like the other amounts.

CREATE TABLE VialEvents (
    VialEventId INTEGER PRIMARY KEY AUTOINCREMENT,
    VialId TEXT NOT NULL REFERENCES Vials (VialId),
    EventType TEXT NOT NULL,
    OccurredAt TEXT NOT NULL,
    DoseId TEXT NULL REFERENCES Doses (DoseId),
    AmountMg TEXT NULL,
    InitialAmountMg TEXT NULL,
    InitialVolumeMl TEXT NULL,
    StartedOn TEXT NULL,
    Notes TEXT NULL,
    FinishedOn TEXT NULL
);

CREATE INDEX IX_VialEvents_VialId ON VialEvents (VialId);

-- Backfill the history of existing vials from what is known now: each was started (with its
-- current contents, as earlier corrections were not kept), the undeleted doses drawn from it,
-- and, if finished, when. Deleted doses are left out. Finished is put at the end of its day so
-- it sorts after that day's doses.

INSERT INTO VialEvents (VialId, EventType, OccurredAt, InitialAmountMg, InitialVolumeMl, StartedOn, Notes)
SELECT VialId, 'Started', StartedOn || 'T00:00:00.0000000Z', InitialAmountMg, InitialVolumeMl, StartedOn, Notes
FROM Vials;

INSERT INTO VialEvents (VialId, EventType, OccurredAt, DoseId, AmountMg)
SELECT VialId, 'DoseDrawn', TakenAt, DoseId, DoseAmountMg
FROM Doses
WHERE VialId IS NOT NULL AND Deleted = 0;

INSERT INTO VialEvents (VialId, EventType, OccurredAt, FinishedOn)
SELECT VialId, 'Finished', FinishedOn || 'T23:59:59.9999999Z', FinishedOn
FROM Vials
WHERE FinishedOn IS NOT NULL;
