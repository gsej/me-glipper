-- The user's permanent ID in Keycloak (the token's "sub"), set the first time they sign in
-- (see UserRepository.LinkOidcSubjectAsync). NULL for a user who has only used an API key.

ALTER TABLE Users ADD COLUMN OidcSubject TEXT;

-- One Keycloak user is one app user. NULLs don't conflict with each other.
CREATE UNIQUE INDEX IX_Users_OidcSubject ON Users (OidcSubject);
