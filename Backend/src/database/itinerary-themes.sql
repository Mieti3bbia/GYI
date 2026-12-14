-- Use the enum labels provided by the application. Archive free text before applying the foreign key.
-- Leave unrecognized themes unset for the editor and preserve the original on subsequent starts.
INSERT INTO fyi.itinerary_theme(name)
SELECT unnest(@themes::text[]) ON CONFLICT DO NOTHING;

UPDATE fyi.itinerary i
SET legacy_theme = coalesce(i.legacy_theme, i.theme),
    theme = (SELECT name FROM fyi.itinerary_theme WHERE lower(name) = lower(btrim(i.theme)))
WHERE i.theme IS NOT NULL AND i.theme <> ALL(@themes);

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conrelid = 'fyi.itinerary'::regclass AND conname = 'itinerary_theme_valid'
    ) THEN
        ALTER TABLE fyi.itinerary ADD CONSTRAINT itinerary_theme_valid
            FOREIGN KEY (theme) REFERENCES fyi.itinerary_theme(name);
    END IF;
END $$;
