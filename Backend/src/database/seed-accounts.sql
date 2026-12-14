-- Account data comes from the same development identities as session authentication.
-- Provision a missing role once even when several accounts share it.
WITH demo AS (
    SELECT * FROM unnest(@ids, @first_names, @last_names, @emails, @roles)
        AS accounts(id, firstname, lastname, email, role_name)
), requested_roles AS (
    SELECT DISTINCT role_name AS name FROM demo
), existing_roles AS (
    SELECT DISTINCT ON (lower(name)) id, name FROM fyi.roles
    WHERE lower(name) IN (SELECT lower(name) FROM requested_roles)
    ORDER BY lower(name), id
), new_roles AS (
    INSERT INTO fyi.roles (name)
    SELECT requested.name FROM requested_roles requested
    WHERE NOT EXISTS (SELECT 1 FROM existing_roles WHERE lower(name) = lower(requested.name))
    RETURNING id, name
)
INSERT INTO fyi.users (id, firstname, lastname, email, password, role_id, created_at)
SELECT demo.id, demo.firstname, demo.lastname, demo.email, '!', role.id,
       CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
FROM demo
JOIN (SELECT id, name FROM existing_roles UNION ALL SELECT id, name FROM new_roles) AS role
  ON lower(role.name) = lower(demo.role_name)
-- A reserved ID belonging to someone else leaves the affected row count short and aborts initialization.
ON CONFLICT (id) DO UPDATE SET role_id = EXCLUDED.role_id
WHERE users.email = EXCLUDED.email;
