-- "Manages" relationships, set by an admin on the Users page: ManagerUserId manages
-- ManagedUserId, which lets the manager act as the managed user (X-Act-As, see ApiKeyAuthFilter).
-- Deleting either user deletes the relationship.

CREATE TABLE Manages (
    ManagerUserId TEXT NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    ManagedUserId TEXT NOT NULL REFERENCES Users (UserId) ON DELETE CASCADE,
    PRIMARY KEY (ManagerUserId, ManagedUserId)
);
