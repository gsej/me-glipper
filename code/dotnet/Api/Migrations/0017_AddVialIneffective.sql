-- A flag marking a vial ineffective: doses drawn from it are left out of the estimated levels and
-- charts. 0 (not ineffective) for existing vials.

ALTER TABLE Vials ADD COLUMN Ineffective INTEGER NOT NULL DEFAULT 0;
