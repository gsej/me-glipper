-- Each vial stores how much medication is left in it (mg). Saving a dose subtracts the dose
-- from the medication's active vial and records which vial it came from (Doses.VialId);
-- deleting the dose adds it back while that vial is still active. The user can also set the
-- remaining amount by hand (e.g. after a spillage). It may go below zero if more is recorded
-- than the vial was made up with. Stored as invariant-culture text, like the other amounts.
--
-- The default is only there to allow adding a NOT NULL column; every existing vial is then set
-- to its initial amount (doses already taken are not subtracted).

ALTER TABLE Vials ADD COLUMN RemainingMg TEXT NOT NULL DEFAULT '0';

UPDATE Vials SET RemainingMg = InitialAmountMg;

-- NULL for doses not drawn from a vial (no active vial when saved, or saved before this).
ALTER TABLE Doses ADD COLUMN VialId TEXT NULL REFERENCES Vials (VialId);
