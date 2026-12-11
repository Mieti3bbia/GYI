DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM gyi.roles
        GROUP BY lower(btrim(name)) HAVING count(*) > 1
    ) THEN
        RAISE EXCEPTION 'Duplicate role names found after normalization; resolve them before initialization.';
    END IF;
    IF EXISTS (
        SELECT 1 FROM gyi.users
        GROUP BY lower(btrim(email)) HAVING count(*) > 1
    ) THEN
        RAISE EXCEPTION 'Duplicate email addresses found after normalization; resolve them before initialization.';
    END IF;
END $$;

CREATE UNIQUE INDEX IF NOT EXISTS roles_normalized_name_unique
    ON gyi.roles (lower(btrim(name)));
CREATE UNIQUE INDEX IF NOT EXISTS users_normalized_email_unique
    ON gyi.users (lower(btrim(email)));

INSERT INTO gyi.roles (name)
SELECT role.name
FROM (VALUES ('Editor'), ('EconomicOperator'), ('Tourist')) AS role(name)
WHERE NOT EXISTS (
    SELECT 1 FROM gyi.roles existing
    WHERE lower(btrim(existing.name)) = lower(role.name)
);
