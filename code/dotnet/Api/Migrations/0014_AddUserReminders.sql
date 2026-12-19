-- Daily dose reminders (see DoseReminderJob). ReminderTime is the user's own reminder time,
-- "HH:mm" in the reminder time zone (Reminders:TimeZone); null means Reminders:DefaultTime.
-- ReminderLastSentOn is the local date ("yyyy-MM-dd") the user's reminder for that day was
-- dealt with, so a day is never sent twice.

ALTER TABLE Users ADD COLUMN ReminderTime TEXT;
ALTER TABLE Users ADD COLUMN ReminderLastSentOn TEXT;
