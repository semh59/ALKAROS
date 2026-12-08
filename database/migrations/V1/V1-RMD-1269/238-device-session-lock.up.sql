-- V1-RMD-1269: a kiosk lock is kept on the session row; NULL means not locked.
ALTER TABLE identity.device_sessions
    ADD COLUMN locked_at timestamptz NULL;
