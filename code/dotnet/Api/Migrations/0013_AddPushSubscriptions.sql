-- Web Push subscriptions: one row per browser/device that has turned on reminders. The
-- endpoint (the push service URL the browser handed out) identifies the device; P256dh and
-- Auth are the keys the message is encrypted with. A subscription belongs to the user holding
-- the device, never to a user they are acting as. Restore keeps the rows of users it restores
-- (see BackupController); deleting a user deletes their subscriptions.

CREATE TABLE PushSubscriptions (
    Endpoint TEXT NOT NULL PRIMARY KEY,
    UserId TEXT NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    P256dh TEXT NOT NULL,
    Auth TEXT NOT NULL,
    CreatedAt TEXT NOT NULL
);

CREATE INDEX IX_PushSubscriptions_UserId ON PushSubscriptions (UserId);
