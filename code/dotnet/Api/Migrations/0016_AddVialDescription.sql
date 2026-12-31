-- An optional free-text description to help identify a vial (e.g. "Blue Pep Pen"). It need not
-- be unique. NULL when there is none. VialEvents keeps the description at the time of the event.

ALTER TABLE Vials ADD COLUMN Description TEXT NULL;
ALTER TABLE VialEvents ADD COLUMN Description TEXT NULL;
