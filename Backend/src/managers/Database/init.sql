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
