-- Admins can view every user and change their admin flag (see UserController). Existing users
-- start as non-admins; the first admin comes from Admin__InitialUser at startup (InitialAdmin.cs).

ALTER TABLE Users ADD COLUMN IsAdmin INTEGER NOT NULL DEFAULT 0;
