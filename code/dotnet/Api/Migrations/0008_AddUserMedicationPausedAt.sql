-- When the user paused a medication (UTC, ISO 8601 round-trip text), or NULL when it is not
-- paused. A paused medication's next-dose reminder is hidden. Recording a new dose of it clears
-- the pause, so a non-NULL value always means the medication is paused right now.

ALTER TABLE UserMedications ADD COLUMN PausedAt TEXT NULL;
