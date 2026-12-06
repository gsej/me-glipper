-- An optional free-text note on a vial (e.g. where it came from). NULL when there is none.

ALTER TABLE Vials ADD COLUMN Notes TEXT NULL;
