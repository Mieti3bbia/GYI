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

ALTER TABLE fyi.users ADD COLUMN IF NOT EXISTS notifications_enabled boolean NOT NULL DEFAULT true;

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
    ADD COLUMN IF NOT EXISTS cover_image_url varchar,
    ADD COLUMN IF NOT EXISTS week_schedule jsonb,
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

-- DatabaseInitializer populates the allowed labels before constraining pre-existing itineraries.
CREATE TABLE IF NOT EXISTS fyi.itinerary_theme (
    name varchar PRIMARY KEY
);

CREATE TABLE IF NOT EXISTS fyi.itinerary (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    title varchar NOT NULL,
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
    ADD COLUMN IF NOT EXISTS legacy_theme varchar,
    ADD COLUMN IF NOT EXISTS geographic_area varchar,
    ADD COLUMN IF NOT EXISTS accepts_economic_stops boolean NOT NULL DEFAULT false,
    DROP CONSTRAINT IF EXISTS itinerary_title_key,
    DROP CONSTRAINT IF EXISTS itinerary_participation_valid,
    DROP CONSTRAINT IF EXISTS itinerary_participation_values_valid;

CREATE INDEX IF NOT EXISTS itinerary_title_lookup ON fyi.itinerary (title);

-- Anonymous links contain only a random reference. Retain the approved names in visit order
-- so an unavailable experience can be identified without reading its unpublished revision.
CREATE TABLE IF NOT EXISTS fyi.shared_route (
    reference uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id) ON DELETE CASCADE,
    experience_ids uuid[] NOT NULL,
    experience_names text[] NOT NULL,
    expires_at timestamptz NOT NULL DEFAULT (now() + interval '30 days'),
    CHECK (cardinality(experience_ids) = cardinality(experience_names))
);

CREATE INDEX IF NOT EXISTS shared_route_expiry ON fyi.shared_route (expires_at);
CREATE INDEX IF NOT EXISTS shared_route_itinerary ON fyi.shared_route (itinerary_id);

-- Existing references continue to represent a selection of individual experiences only.
ALTER TABLE fyi.shared_route
    ADD COLUMN IF NOT EXISTS package_ids uuid[] NOT NULL DEFAULT '{}',
    ADD COLUMN IF NOT EXISTS package_names text[] NOT NULL DEFAULT '{}';

UPDATE fyi.itinerary SET status = 'pending' WHERE status IN ('Draft', 'draft');

-- Older installations could hide an itinerary without resetting its participation flag.
UPDATE fyi.itinerary SET accepts_economic_stops = false
WHERE status = 'withdrawn' AND accepts_economic_stops;

-- The last-update fields alone cannot retain a decision across later edits or repeated withdrawals.
CREATE TABLE IF NOT EXISTS fyi.itinerary_publication_history (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id) ON DELETE CASCADE,
    previous_status text NOT NULL,
    status text NOT NULL,
    editor_id uuid NOT NULL REFERENCES fyi.users (id),
    decided_at timestamptz NOT NULL,
    CHECK ((previous_status IN ('pending', 'withdrawn') AND status = 'confirmed')
        OR (previous_status = 'confirmed' AND status = 'withdrawn'))
);

CREATE INDEX IF NOT EXISTS itinerary_publication_history_itinerary
    ON fyi.itinerary_publication_history (itinerary_id, id);

CREATE TABLE IF NOT EXISTS fyi.itinerary_participation_history (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id) ON DELETE CASCADE,
    previous_accepts_economic_stops boolean NOT NULL,
    accepts_economic_stops boolean NOT NULL,
    editor_id uuid NOT NULL REFERENCES fyi.users (id),
    changed_at timestamptz NOT NULL,
    CHECK (previous_accepts_economic_stops <> accepts_economic_stops)
);

CREATE INDEX IF NOT EXISTS itinerary_participation_history_itinerary
    ON fyi.itinerary_participation_history (itinerary_id, id);

CREATE OR REPLACE FUNCTION fyi.archive_itinerary_participation_change()
RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    INSERT INTO fyi.itinerary_participation_history
        (itinerary_id, previous_accepts_economic_stops, accepts_economic_stops, editor_id, changed_at)
    VALUES (NEW.id, OLD.accepts_economic_stops, NEW.accepts_economic_stops, NEW.updated_by, clock_timestamp());
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS archive_itinerary_participation_change ON fyi.itinerary;
CREATE TRIGGER archive_itinerary_participation_change
    AFTER UPDATE OF accepts_economic_stops ON fyi.itinerary
    FOR EACH ROW
    WHEN (OLD.accepts_economic_stops IS DISTINCT FROM NEW.accepts_economic_stops)
    EXECUTE FUNCTION fyi.archive_itinerary_participation_change();

ALTER TABLE fyi.stop
    ADD COLUMN IF NOT EXISTS draft_itinerary_id uuid REFERENCES fyi.itinerary (id);

-- Distinct catalog sites may share a name or a building. Keep both legacy constraints for manual stops.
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
SELECT itinerary_id, departure_stop_id, arrival_stop_id, segment_order
FROM (
    SELECT itinerary_id, stop_id AS departure_stop_id,
           row_number() OVER (PARTITION BY itinerary_id ORDER BY "order", id) AS segment_order,
           lead(stop_id) OVER (PARTITION BY itinerary_id ORDER BY "order", id) AS arrival_stop_id
    FROM fyi.itinerary_stops
) AS ordered
WHERE arrival_stop_id IS NOT NULL;

-- A ranking belongs to the directed leg, even when its position in the itinerary changes.
-- An unconfigured leg uses the catalog order. Scores and positions are never persisted here.
CREATE TABLE IF NOT EXISTS fyi.segment_ranking (
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id) ON DELETE CASCADE,
    departure_stop_id uuid NOT NULL REFERENCES fyi.stop (id) ON DELETE CASCADE,
    arrival_stop_id uuid NOT NULL REFERENCES fyi.stop (id) ON DELETE CASCADE,
    enabled boolean NOT NULL DEFAULT false,
    PRIMARY KEY (itinerary_id, departure_stop_id, arrival_stop_id)
);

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

-- The schema initializer runs in one transaction. Backfilling older proposals must not
-- create fictitious operator edits, advance updated_at or change an approval.
DROP TRIGGER IF EXISTS archive_economic_stop_proposal ON fyi.economic_stop_proposal;

ALTER TABLE fyi.economic_stop_proposal
    ADD COLUMN IF NOT EXISTS pricing_type text,
    ADD COLUMN IF NOT EXISTS rejection_reason text,
    ADD COLUMN IF NOT EXISTS revision integer NOT NULL DEFAULT 1,
    ADD COLUMN IF NOT EXISTS updated_at timestamptz,
    ADD COLUMN IF NOT EXISTS resubmitted_from_id uuid REFERENCES fyi.economic_stop_proposal (id),
    -- Keep the original ID even if its itinerary is subsequently deleted.
    ADD COLUMN IF NOT EXISTS copied_from_id uuid,
    ADD COLUMN IF NOT EXISTS availability jsonb,
    ADD COLUMN IF NOT EXISTS duration_minutes integer,
    -- US11. Existing experiences have no cancellation restriction. Zero is a distinct, valid value.
    ADD COLUMN IF NOT EXISTS cancellation_deadline_hours integer CHECK (cancellation_deadline_hours >= 0),
    DROP CONSTRAINT IF EXISTS economic_stop_proposal_availability_check,
    ADD CONSTRAINT economic_stop_proposal_availability_check
        CHECK (availability IS NULL OR jsonb_typeof(availability) = 'array'),
    DROP CONSTRAINT IF EXISTS economic_stop_proposal_duration_check,
    ADD CONSTRAINT economic_stop_proposal_duration_check CHECK (duration_minutes IS NULL OR duration_minutes > 0),
    DROP CONSTRAINT IF EXISTS economic_stop_proposal_status_check,
    ADD CONSTRAINT economic_stop_proposal_status_check
        CHECK (status IN ('pending', 'approved', 'rejected', 'obsolete', 'removed', 'withdrawn'));

UPDATE fyi.economic_stop_proposal
SET updated_at = greatest(created_at, reviewed_at)
WHERE updated_at IS NULL;

UPDATE fyi.economic_stop_proposal
SET pricing_type = CASE WHEN price = 0 THEN 'Free' ELSE 'Paid' END
WHERE pricing_type IS NULL;

ALTER TABLE fyi.economic_stop_proposal
    ALTER COLUMN pricing_type SET NOT NULL,
    DROP CONSTRAINT IF EXISTS economic_stop_proposal_pricing_check,
    ADD CONSTRAINT economic_stop_proposal_pricing_check
        CHECK ((pricing_type = 'Free' AND price = 0) OR (pricing_type = 'Paid' AND price > 0)),
    ALTER COLUMN updated_at SET DEFAULT clock_timestamp(),
    ALTER COLUMN updated_at SET NOT NULL;

CREATE TABLE IF NOT EXISTS fyi.economic_stop_proposal_history (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    proposal_id uuid NOT NULL REFERENCES fyi.economic_stop_proposal (id) ON DELETE CASCADE,
    snapshot jsonb NOT NULL
);

CREATE INDEX IF NOT EXISTS economic_stop_proposal_history_proposal
    ON fyi.economic_stop_proposal_history (proposal_id, id);

CREATE OR REPLACE FUNCTION fyi.archive_economic_stop_proposal()
RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    INSERT INTO fyi.economic_stop_proposal_history (proposal_id, snapshot)
    VALUES (OLD.id, to_jsonb(OLD));
    NEW.updated_at := clock_timestamp();
    RETURN NEW;
END $$;

CREATE TRIGGER archive_economic_stop_proposal
    BEFORE UPDATE ON fyi.economic_stop_proposal
    FOR EACH ROW WHEN (OLD.* IS DISTINCT FROM NEW.*)
    EXECUTE FUNCTION fyi.archive_economic_stop_proposal();

CREATE INDEX IF NOT EXISTS economic_stop_proposal_itinerary ON fyi.economic_stop_proposal (itinerary_id);
CREATE INDEX IF NOT EXISTS economic_stop_proposal_operator ON fyi.economic_stop_proposal (operator_id);
CREATE INDEX IF NOT EXISTS economic_stop_proposal_resubmitted_from
    ON fyi.economic_stop_proposal (resubmitted_from_id) WHERE resubmitted_from_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS economic_stop_proposal_copied_from
    ON fyi.economic_stop_proposal (copied_from_id) WHERE copied_from_id IS NOT NULL;

-- One anonymous vote per experience and session. The comment id changes with the text
-- so that a moderation action cannot hide a replacement the editor has never seen.
CREATE TABLE IF NOT EXISTS fyi.experience_rating (
    experience_id uuid NOT NULL REFERENCES fyi.economic_stop_proposal (id) ON DELETE CASCADE,
    session_id uuid NOT NULL,
    score smallint NOT NULL CHECK (score BETWEEN 1 AND 5),
    comment text CHECK (char_length(comment) BETWEEN 1 AND 500),
    comment_id uuid NOT NULL DEFAULT gen_random_uuid(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    hidden_by uuid REFERENCES fyi.users (id),
    hidden_at timestamptz,
    hidden_reason text,
    PRIMARY KEY (experience_id, session_id),
    UNIQUE (comment_id),
    CHECK ((hidden_by IS NULL AND hidden_at IS NULL AND hidden_reason IS NULL) OR
           (comment IS NOT NULL AND hidden_by IS NOT NULL AND hidden_at IS NOT NULL AND
            hidden_reason IS NOT NULL AND btrim(hidden_reason) <> ''))
);

CREATE TABLE IF NOT EXISTS fyi.experience_package (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id) ON DELETE CASCADE,
    operator_id uuid NOT NULL REFERENCES fyi.users (id),
    departure_stop_id uuid NOT NULL,
    arrival_stop_id uuid NOT NULL,
    departure_name text NOT NULL,
    arrival_name text NOT NULL,
    name text NOT NULL CHECK (btrim(name) <> ''),
    price numeric NOT NULL CHECK (price > 0 AND price = round(price, 2)),
    status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending', 'approved', 'rejected', 'unavailable')),
    revision integer NOT NULL DEFAULT 1,
    rejection_reason text,
    reviewed_by uuid REFERENCES fyi.users (id),
    reviewed_at timestamptz,
    updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS experience_package_owner ON fyi.experience_package (operator_id);
CREATE INDEX IF NOT EXISTS experience_package_route ON fyi.experience_package (itinerary_id);

CREATE TABLE IF NOT EXISTS fyi.experience_package_item (
    package_id uuid NOT NULL REFERENCES fyi.experience_package (id) ON DELETE CASCADE,
    proposal_id uuid NOT NULL REFERENCES fyi.economic_stop_proposal (id) ON DELETE CASCADE,
    position integer NOT NULL CHECK (position > 0),
    PRIMARY KEY (package_id, proposal_id),
    UNIQUE (package_id, position)
);
CREATE INDEX IF NOT EXISTS experience_package_member ON fyi.experience_package_item (proposal_id);

-- A package keeps one public id while every submission owns a separate row and member list.
-- Existing ids (including those stored in anonymous links) remain valid after the upgrade.
ALTER TABLE fyi.experience_package
    ADD COLUMN IF NOT EXISTS package_id uuid,
    ADD COLUMN IF NOT EXISTS created_at timestamptz,
    ADD COLUMN IF NOT EXISTS archived_at timestamptz,
    ADD COLUMN IF NOT EXISTS deleted_at timestamptz;
UPDATE fyi.experience_package SET package_id = id, created_at = updated_at WHERE package_id IS NULL;
ALTER TABLE fyi.experience_package
    ALTER COLUMN package_id SET NOT NULL,
    ALTER COLUMN created_at SET NOT NULL,
    ALTER COLUMN created_at SET DEFAULT now();
CREATE UNIQUE INDEX IF NOT EXISTS package_revision ON fyi.experience_package (package_id, revision);
CREATE UNIQUE INDEX IF NOT EXISTS package_one_pending ON fyi.experience_package (package_id)
    WHERE status = 'pending' AND archived_at IS NULL AND deleted_at IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS package_one_approved ON fyi.experience_package (package_id)
    WHERE status = 'approved' AND archived_at IS NULL AND deleted_at IS NULL;

-- A later revision of a proposal must not rewrite the contents of a past package version.
ALTER TABLE fyi.experience_package_item
    ADD COLUMN IF NOT EXISTS name text,
    ADD COLUMN IF NOT EXISTS price numeric;
UPDATE fyi.experience_package_item m SET name = p.name, price = p.price
FROM fyi.economic_stop_proposal p WHERE p.id = m.proposal_id AND m.name IS NULL;
ALTER TABLE fyi.experience_package_item ALTER COLUMN name SET NOT NULL, ALTER COLUMN price SET NOT NULL;

-- Remember which approved versions the visitor saw. Prices are always read from our versions.
ALTER TABLE fyi.shared_route ADD COLUMN IF NOT EXISTS package_revisions integer[];
UPDATE fyi.shared_route s SET package_revisions = ARRAY(
    SELECT COALESCE(b.revision, 0) FROM unnest(s.package_ids) WITH ORDINALITY AS item(id, pos)
    LEFT JOIN fyi.experience_package b ON b.id = item.id AND b.status = 'approved'
    ORDER BY pos
) WHERE s.package_revisions IS NULL;
ALTER TABLE fyi.shared_route ALTER COLUMN package_revisions SET NOT NULL,
    ALTER COLUMN package_revisions SET DEFAULT '{}';

-- Re-approving a revised experience must never silently reactivate the old package.
-- All withdrawal, revision, removal and segment changes pass through this transition.
CREATE OR REPLACE FUNCTION fyi.invalidate_experience_packages()
RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    UPDATE fyi.experience_package b SET status = 'unavailable', updated_at = clock_timestamp()
    FROM fyi.experience_package_item m
    WHERE m.proposal_id = OLD.id AND b.id = m.package_id AND b.status IN ('pending', 'approved')
      AND b.archived_at IS NULL AND b.deleted_at IS NULL;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS invalidate_experience_packages ON fyi.economic_stop_proposal;
CREATE TRIGGER invalidate_experience_packages
    AFTER UPDATE ON fyi.economic_stop_proposal FOR EACH ROW
    WHEN (OLD.status = 'approved' AND (NEW.status <> 'approved' OR NEW.revision <> OLD.revision))
    EXECUTE FUNCTION fyi.invalidate_experience_packages();

CREATE TABLE IF NOT EXISTS fyi.economic_operator_cap (
    operator_id uuid NOT NULL REFERENCES fyi.users (id) ON DELETE CASCADE,
    cap integer NOT NULL CHECK (cap BETWEEN 1 AND 99999),
    PRIMARY KEY (operator_id, cap)
);

CREATE INDEX IF NOT EXISTS economic_operator_cap_lookup ON fyi.economic_operator_cap (cap);

CREATE TABLE IF NOT EXISTS fyi.economic_operator_area (
    operator_id uuid PRIMARY KEY REFERENCES fyi.users (id) ON DELETE CASCADE,
    latitude double precision NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude double precision NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    radius_km double precision NOT NULL CHECK (radius_km > 0 AND radius_km < 'Infinity')
);

-- Shortest spherical distance to the finite arc AB. All inputs are in degrees.
-- Project onto the great circle, falling back to the nearer endpoint outside the arc.
CREATE OR REPLACE FUNCTION fyi.segment_distance_km(
    latitude double precision, longitude double precision,
    a_lat double precision, a_lon double precision, b_lat double precision, b_lon double precision)
RETURNS double precision LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    earth_km CONSTANT double precision := 6371.0088;
    p double precision := radians(latitude);
    a double precision := radians(a_lat);
    b double precision := radians(b_lat);
    ap_lon double precision := radians(longitude - a_lon);
    ab_lon double precision := radians(b_lon - a_lon);
    -- Components of P and B in the local east, north and radial frame at A.
    pe double precision := cos(p) * sin(ap_lon);
    pn double precision := cos(a) * sin(p) - sin(a) * cos(p) * cos(ap_lon);
    pr double precision := sin(a) * sin(p) + cos(a) * cos(p) * cos(ap_lon);
    be double precision := cos(b) * sin(ab_lon);
    bn double precision := cos(a) * sin(b) - sin(a) * cos(b) * cos(ab_lon);
    br double precision := sin(a) * sin(b) + cos(a) * cos(b) * cos(ab_lon);
    norm double precision := sqrt(be * be + bn * bn);
    along_arc double precision;
BEGIN
    IF norm > 1e-14 THEN
        along_arc := atan2((pe * be + pn * bn) / norm, pr);
        IF along_arc BETWEEN 0 AND atan2(norm, br) THEN
            RETURN earth_km * asin(least(1.0, abs(pe * bn - pn * be) / norm));
        END IF;
    END IF;
    -- Also handles coincident endpoints and the ambiguous antipodal case.
    RETURN earth_km * least(
        atan2(sqrt(pe * pe + pn * pn), pr),
        atan2(sqrt(power(pe * br - pr * be, 2) + power(pn * br - pr * bn, 2)
                   + power(pe * bn - pn * be, 2)), pe * be + pn * bn + pr * br));
END $$;

CREATE OR REPLACE VIEW fyi.open_segments AS
SELECT i.id AS itinerary_id, i.title, s.segment_order,
       a.id AS departure_stop_id, a.name AS departure_name, a.coordinatey AS departure_lat, a.coordinatex AS departure_lon,
       b.id AS arrival_stop_id, b.name AS arrival_name, b.coordinatey AS arrival_lat, b.coordinatex AS arrival_lon
FROM fyi.itinerary i
JOIN fyi.itinerary_segments s ON s.itinerary_id = i.id
JOIN fyi.stop a ON a.id = s.departure_stop_id
JOIN fyi.stop b ON b.id = s.arrival_stop_id
WHERE i.status = 'confirmed' AND i.accepts_economic_stops;

CREATE TABLE IF NOT EXISTS fyi.itinerary_notification (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    operator_id uuid NOT NULL REFERENCES fyi.users (id) ON DELETE CASCADE,
    itinerary_id uuid NOT NULL REFERENCES fyi.itinerary (id) ON DELETE CASCADE,
    matching_caps integer[] NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    read_at timestamptz
);

ALTER TABLE fyi.itinerary_notification
    ADD COLUMN IF NOT EXISTS matched_area boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS proposal_id uuid REFERENCES fyi.economic_stop_proposal (id) ON DELETE CASCADE,
    ADD COLUMN IF NOT EXISTS package_version_id uuid REFERENCES fyi.experience_package (id) ON DELETE CASCADE,
    ADD COLUMN IF NOT EXISTS proposal_revision integer,
    ADD COLUMN IF NOT EXISTS outcome text,
    ADD COLUMN IF NOT EXISTS proposal_name text,
    ADD COLUMN IF NOT EXISTS departure_name text,
    ADD COLUMN IF NOT EXISTS arrival_name text,
    ADD COLUMN IF NOT EXISTS rejection_reason text;

-- Existing proposal notices were generated for rejections.
UPDATE fyi.itinerary_notification n
SET proposal_revision = p.revision, outcome = 'rejected', proposal_name = p.name,
    departure_name = p.departure_name, arrival_name = p.arrival_name, rejection_reason = p.rejection_reason
FROM fyi.economic_stop_proposal p
WHERE n.proposal_id = p.id AND n.proposal_revision IS NULL;

CREATE UNIQUE INDEX IF NOT EXISTS itinerary_notification_proposal_revision
    ON fyi.itinerary_notification (proposal_id, proposal_revision) WHERE proposal_id IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS itinerary_notification_package_version
    ON fyi.itinerary_notification (package_version_id) WHERE package_version_id IS NOT NULL;
DROP INDEX IF EXISTS fyi.itinerary_notification_proposal;
CREATE INDEX IF NOT EXISTS itinerary_notification_inbox
    ON fyi.itinerary_notification (operator_id, created_at DESC, id);
CREATE INDEX IF NOT EXISTS itinerary_notification_itinerary
    ON fyi.itinerary_notification (itinerary_id);

CREATE OR REPLACE FUNCTION fyi.notify_operators_on_itinerary_open()
RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    INSERT INTO fyi.itinerary_notification (operator_id, itinerary_id, matching_caps, matched_area)
    SELECT matches.operator_id, NEW.id,
           coalesce(array_agg(DISTINCT cap ORDER BY cap) FILTER (WHERE cap IS NOT NULL), '{}'),
           bool_or(cap IS NULL)
    FROM (
        SELECT activity.operator_id, activity.cap
        FROM fyi.itinerary_stops links
        JOIN fyi.stop s ON s.id = links.stop_id
        JOIN fyi.economic_operator_cap activity ON activity.cap = s.cap
        WHERE links.itinerary_id = NEW.id
        UNION ALL
        SELECT area.operator_id, NULL::integer
        FROM fyi.economic_operator_area area
        WHERE EXISTS (
            SELECT 1 FROM fyi.open_segments leg
            WHERE leg.itinerary_id = NEW.id
              AND fyi.segment_distance_km(area.latitude, area.longitude, leg.departure_lat, leg.departure_lon,
                                          leg.arrival_lat, leg.arrival_lon) <= area.radius_km
        )
    ) matches
    JOIN fyi.users recipient ON recipient.id = matches.operator_id AND recipient.notifications_enabled
    GROUP BY matches.operator_id;

    RETURN NEW;
END $$;

-- Publish and reopen events share the same transaction as the notification.
DROP TRIGGER IF EXISTS notify_operators_on_itinerary_open ON fyi.itinerary;
CREATE TRIGGER notify_operators_on_itinerary_open
    AFTER UPDATE OF status, accepts_economic_stops ON fyi.itinerary
    FOR EACH ROW
    WHEN (NEW.status = 'confirmed' AND NEW.accepts_economic_stops
          AND (OLD.status <> 'confirmed' OR NOT OLD.accepts_economic_stops))
    EXECUTE FUNCTION fyi.notify_operators_on_itinerary_open();
