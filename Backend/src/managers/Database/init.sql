CREATE SCHEMA IF NOT EXISTS gyi;

CREATE TABLE IF NOT EXISTS gyi.roles (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name varchar NOT NULL
);

CREATE TABLE IF NOT EXISTS gyi.users (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    firstname varchar NOT NULL,
    lastname varchar NOT NULL,
    email varchar NOT NULL UNIQUE,
    password varchar NOT NULL,
    role_id uuid NOT NULL REFERENCES gyi.roles (id),
    created_at timestamp,
    updated_at timestamp
);

CREATE TABLE IF NOT EXISTS gyi.itinerary (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    title varchar NOT NULL UNIQUE,
    theme varchar,
    description varchar NOT NULL,
    geographic_area varchar,
    status varchar NOT NULL,
    is_customizable boolean NOT NULL,
    created_by uuid REFERENCES gyi.users (id),
    updated_by uuid REFERENCES gyi.users (id),
    created_at timestamp,
    updated_at timestamp
);

ALTER TABLE gyi.itinerary
    ADD COLUMN IF NOT EXISTS theme varchar,
    ADD COLUMN IF NOT EXISTS geographic_area varchar;

CREATE TABLE IF NOT EXISTS gyi.itinerary_fixed_stop (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    itinerary_id uuid NOT NULL REFERENCES gyi.itinerary (id) ON DELETE CASCADE,
    name varchar NOT NULL,
    description varchar NOT NULL,
    latitude numeric NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude numeric NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    created_at timestamp NOT NULL DEFAULT (CURRENT_TIMESTAMP AT TIME ZONE 'UTC'),
    updated_at timestamp
);

CREATE INDEX IF NOT EXISTS itinerary_fixed_stop_itinerary_idx
    ON gyi.itinerary_fixed_stop (itinerary_id, created_at, id);
