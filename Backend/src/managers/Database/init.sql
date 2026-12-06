CREATE SCHEMA IF NOT EXISTS fyi;

CREATE TABLE IF NOT EXISTS fyi.roles (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name varchar NOT NULL
);

CREATE TABLE IF NOT EXISTS fyi.users (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    firstname varchar NOT NULL,
    lastname varchar NOT NULL,
    email varchar NOT NULL UNIQUE,
    password varchar NOT NULL, -- store password hashes
    role_id uuid NOT NULL REFERENCES fyi.roles (id),
    created_at timestamp,
    updated_at timestamp
);

CREATE TABLE IF NOT EXISTS fyi.stop (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name varchar NOT NULL,
    description varchar NOT NULL,
    status varchar NOT NULL,
    cap numeric NOT NULL,
    price numeric NOT NULL CHECK (price >= 0),
    coordinatex numeric NOT NULL,
    coordinatey numeric NOT NULL,
    proposed_by uuid NOT NULL REFERENCES fyi.users (id),
    created_at timestamp,
    updated_at timestamp,
    approved_by uuid REFERENCES fyi.users (id),
    approved_at timestamp
);

ALTER TABLE fyi.stop
    ADD COLUMN IF NOT EXISTS is_fixed boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS municipality varchar,
    ADD COLUMN IF NOT EXISTS province varchar,
    ADD COLUMN IF NOT EXISTS source_url varchar,
    DROP CONSTRAINT IF EXISTS stop_name_key,
    DROP CONSTRAINT IF EXISTS stop_coordinates_unique;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conrelid = 'fyi.stop'::regclass AND conname = 'stop_coordinates_valid'
    ) THEN
        ALTER TABLE fyi.stop ADD CONSTRAINT stop_coordinates_valid
            CHECK (coordinatey BETWEEN -90 AND 90 AND coordinatex BETWEEN -180 AND 180) NOT VALID;
    END IF;
END $$;

-- Distinct catalog sites may share a name or a building. Keep both legacy constraints for manual stops.
CREATE TABLE IF NOT EXISTS fyi.itinerary (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    title varchar NOT NULL UNIQUE,
    theme varchar,
    description varchar NOT NULL,
    geographic_area varchar,
    status varchar NOT NULL,
    is_customizable boolean NOT NULL,
    created_by uuid REFERENCES fyi.users (id),
    updated_by uuid REFERENCES fyi.users (id),
    created_at timestamp,
    updated_at timestamp
);

ALTER TABLE fyi.itinerary
    ADD COLUMN IF NOT EXISTS theme varchar,
    ADD COLUMN IF NOT EXISTS geographic_area varchar,
    ADD COLUMN IF NOT EXISTS accepts_economic_stops boolean NOT NULL DEFAULT false,
    DROP CONSTRAINT IF EXISTS itinerary_participation_valid,
    DROP CONSTRAINT IF EXISTS itinerary_participation_values_valid;

UPDATE fyi.itinerary SET status = 'pending' WHERE status IN ('Draft', 'draft');

ALTER TABLE fyi.stop
    ADD COLUMN IF NOT EXISTS draft_itinerary_id uuid REFERENCES fyi.itinerary (id);

CREATE UNIQUE INDEX IF NOT EXISTS stop_catalog_manual_name_unique
    ON fyi.stop (name) WHERE source_url IS NULL AND draft_itinerary_id IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS stop_catalog_manual_coordinates_unique
    ON fyi.stop (coordinatex, coordinatey) WHERE source_url IS NULL AND draft_itinerary_id IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS stop_catalog_source_url_unique
    ON fyi.stop (source_url) WHERE draft_itinerary_id IS NULL;
DROP INDEX IF EXISTS fyi.stop_source_url_unique;
DROP INDEX IF EXISTS fyi.stop_manual_name_unique;
DROP INDEX IF EXISTS fyi.stop_manual_coordinates_unique;

CREATE TABLE IF NOT EXISTS fyi.itinerary_stops (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id),
    stop_id uuid NOT NULL REFERENCES fyi.stop (id),
    "order" numeric NOT NULL,
    created_by uuid REFERENCES fyi.users (id),
    updated_by uuid REFERENCES fyi.users (id),
    created_at timestamp,
    updated_at timestamp
);

CREATE INDEX IF NOT EXISTS itinerary_stops_itinerary_order
    ON fyi.itinerary_stops (itinerary_id, "order");

CREATE OR REPLACE VIEW fyi.itinerary_segments AS
SELECT itinerary_id, departure_stop_id, arrival_stop_id
FROM (
    SELECT itinerary_id, stop_id AS departure_stop_id,
           lead(stop_id) OVER (PARTITION BY itinerary_id ORDER BY "order", id) AS arrival_stop_id
    FROM fyi.itinerary_stops
) AS ordered
WHERE arrival_stop_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS fyi.economic_stop_proposal (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id) ON DELETE CASCADE,
    operator_id uuid NOT NULL REFERENCES fyi.users (id),
    -- Retain the original leg in the history if the editor removes a fixed stop.
    departure_stop_id uuid NOT NULL,
    arrival_stop_id uuid NOT NULL,
    departure_name text NOT NULL,
    arrival_name text NOT NULL,
    name text NOT NULL,
    description text NOT NULL,
    latitude numeric NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude numeric NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    price numeric NOT NULL CHECK (price BETWEEN 0 AND 9999999.99 AND price = round(price, 2)),
    status text NOT NULL DEFAULT 'pending',
    created_at timestamptz NOT NULL DEFAULT now(),
    reviewed_by uuid REFERENCES fyi.users (id),
    reviewed_at timestamptz
);

ALTER TABLE fyi.economic_stop_proposal
    DROP CONSTRAINT IF EXISTS economic_stop_proposal_status_check,
    ADD CONSTRAINT economic_stop_proposal_status_check
        CHECK (status IN ('pending', 'approved', 'rejected', 'obsolete', 'removed'));

CREATE INDEX IF NOT EXISTS economic_stop_proposal_itinerary ON fyi.economic_stop_proposal (itinerary_id);
CREATE INDEX IF NOT EXISTS economic_stop_proposal_operator ON fyi.economic_stop_proposal (operator_id);
