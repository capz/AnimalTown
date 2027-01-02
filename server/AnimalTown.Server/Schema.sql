CREATE TABLE IF NOT EXISTS players (
 id uuid PRIMARY KEY, name varchar(16) NOT NULL UNIQUE,
 salt bytea NOT NULL, password bytea NOT NULL, state bytea NOT NULL,
 revision bigint NOT NULL DEFAULT 0, chat_restricted boolean NOT NULL DEFAULT false
);
-- The old combined payload is retained only until that row is migrated.
ALTER TABLE players ALTER COLUMN state DROP NOT NULL;
ALTER TABLE players ADD COLUMN IF NOT EXISTS town_data bytea;
ALTER TABLE players ADD COLUMN IF NOT EXISTS house_positions bytea;
ALTER TABLE players ADD COLUMN IF NOT EXISTS shop_states bytea;
ALTER TABLE players ADD COLUMN IF NOT EXISTS player_villager bytea;
ALTER TABLE players ADD COLUMN IF NOT EXISTS player_villager2 bytea;
ALTER TABLE players ADD COLUMN IF NOT EXISTS player_villager3 bytea;
ALTER TABLE players ADD COLUMN IF NOT EXISTS player_villager4 bytea;
ALTER TABLE players DROP CONSTRAINT IF EXISTS players_complete_save_set;
ALTER TABLE players ADD CONSTRAINT players_complete_save_set CHECK (
 (state IS NOT NULL AND town_data IS NULL AND house_positions IS NULL AND shop_states IS NULL AND player_villager IS NULL AND player_villager2 IS NULL AND player_villager3 IS NULL AND player_villager4 IS NULL)
 OR (state IS NULL AND town_data IS NOT NULL AND house_positions IS NOT NULL AND shop_states IS NOT NULL AND player_villager IS NOT NULL AND
  ((player_villager2 IS NULL AND player_villager3 IS NULL AND player_villager4 IS NULL AND CASE WHEN octet_length(town_data)>=8 THEN get_byte(town_data,4) BETWEEN 1 AND 3 ELSE false END) OR (player_villager2 IS NOT NULL AND player_villager3 IS NOT NULL AND player_villager4 IS NOT NULL))));
CREATE TABLE IF NOT EXISTS sessions (
 token_hash text PRIMARY KEY, player uuid NOT NULL REFERENCES players(id), expires timestamptz NOT NULL
);
CREATE TABLE IF NOT EXISTS friends (
 sender uuid NOT NULL REFERENCES players(id), recipient uuid NOT NULL REFERENCES players(id),
 PRIMARY KEY(sender,recipient), CHECK(sender<>recipient)
);
CREATE TABLE IF NOT EXISTS online_friend_codes (
 player uuid PRIMARY KEY REFERENCES players(id), code varchar(8) NOT NULL UNIQUE
);
CREATE TABLE IF NOT EXISTS blocks (
 blocker uuid NOT NULL REFERENCES players(id), blocked uuid NOT NULL REFERENCES players(id),
 PRIMARY KEY(blocker,blocked), CHECK(blocker<>blocked)
);
CREATE TABLE IF NOT EXISTS gates (host uuid PRIMARY KEY REFERENCES players(id), expires timestamptz NOT NULL);
ALTER TABLE gates ADD COLUMN IF NOT EXISTS generation uuid NOT NULL DEFAULT gen_random_uuid();
CREATE TABLE IF NOT EXISTS visits (
 id uuid PRIMARY KEY, host uuid NOT NULL REFERENCES players(id), guest uuid NOT NULL REFERENCES players(id),
 expires timestamptz NOT NULL, ended boolean NOT NULL DEFAULT false, CHECK(host<>guest)
);
CREATE UNIQUE INDEX IF NOT EXISTS one_active_visit ON visits(guest) WHERE NOT ended;
CREATE TABLE IF NOT EXISTS listings (
 id uuid PRIMARY KEY, seller uuid NOT NULL REFERENCES players(id), item int NOT NULL CHECK(item>0),
 price int NOT NULL CHECK(price BETWEEN 1 AND 999999), buyer uuid REFERENCES players(id), cancelled boolean NOT NULL DEFAULT false
);
CREATE TABLE IF NOT EXISTS grants (
 id uuid PRIMARY KEY, player uuid NOT NULL REFERENCES players(id), item int NOT NULL, claimed boolean NOT NULL DEFAULT false,
 source text NOT NULL UNIQUE
);
CREATE TABLE IF NOT EXISTS operations (
 player uuid NOT NULL REFERENCES players(id), id uuid NOT NULL, fingerprint text NOT NULL, result jsonb NOT NULL,
 PRIMARY KEY(player,id)
);
CREATE TABLE IF NOT EXISTS tents (
 host uuid NOT NULL REFERENCES players(id), guest uuid NOT NULL REFERENCES players(id), x int NOT NULL, z int NOT NULL,
 removal_day int, PRIMARY KEY(host,guest)
);
CREATE TABLE IF NOT EXISTS reports (
 id uuid PRIMARY KEY, reporter uuid NOT NULL REFERENCES players(id), reported uuid NOT NULL REFERENCES players(id),
 lines jsonb NOT NULL, created timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS gate_removals (
 host uuid NOT NULL REFERENCES gates(host) ON DELETE CASCADE,
 guest uuid NOT NULL REFERENCES players(id),
 PRIMARY KEY(host,guest)
);
CREATE TABLE IF NOT EXISTS device_links (
 secret_hash text PRIMARY KEY,
 user_code_hash text NOT NULL UNIQUE,
 expires timestamptz NOT NULL,
 player uuid REFERENCES players(id)
);
ALTER TABLE device_links ADD COLUMN IF NOT EXISTS restore_container text;
ALTER TABLE device_links ADD COLUMN IF NOT EXISTS restore_parent bigint;
ALTER TABLE device_links ADD COLUMN IF NOT EXISTS restore_sha text;
ALTER TABLE device_links ADD COLUMN IF NOT EXISTS restore_data bytea;
CREATE INDEX IF NOT EXISTS device_links_expiry ON device_links(expires);
CREATE TABLE IF NOT EXISTS devices (
 id uuid PRIMARY KEY,
 player uuid NOT NULL REFERENCES players(id),
 town_identity text NOT NULL CHECK(town_identity ~ '^[0-9A-F]{16}$'),
 access_hash text NOT NULL UNIQUE,
 refresh_hash text NOT NULL UNIQUE,
 access_expires timestamptz NOT NULL,
 expires timestamptz NOT NULL,
 generation bigint NOT NULL DEFAULT 1 CHECK(generation>=1),
 previous_refresh_hash text,
 last_rotation uuid,
 rotation_nonce text,
 revoked_at timestamptz
);
CREATE UNIQUE INDEX IF NOT EXISTS one_active_device_per_account ON devices(player) WHERE revoked_at IS NULL;
ALTER TABLE device_links ADD COLUMN IF NOT EXISTS town_identity text;
ALTER TABLE device_links ADD COLUMN IF NOT EXISTS device uuid REFERENCES devices(id);
CREATE TABLE IF NOT EXISTS initial_town_imports (
 player uuid PRIMARY KEY REFERENCES players(id),
 town_identity text NOT NULL UNIQUE,
 fingerprint text NOT NULL,
 revision bigint NOT NULL,
 save_commit bytea NOT NULL,
 save_records bytea[] NOT NULL CHECK(cardinality(save_records)=7)
);
ALTER TABLE initial_town_imports ADD COLUMN IF NOT EXISTS card_container text;
ALTER TABLE initial_town_imports ADD COLUMN IF NOT EXISTS town_link_code text;
-- Public helipad codes never expose the private restore credential.
CREATE TABLE IF NOT EXISTS town_visit_codes (
 town text PRIMARY KEY REFERENCES initial_town_imports(town_identity) ON DELETE CASCADE,
 code varchar(8) NOT NULL UNIQUE CHECK(code ~ '^[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{8}$')
);
-- Keep old codes as optional lookup aliases. Existing towns receive an ID
-- once, and retiring a town does not recycle its public identifier.
ALTER TABLE town_visit_codes ALTER COLUMN code DROP NOT NULL;
ALTER TABLE town_visit_codes ADD COLUMN IF NOT EXISTS public_id integer GENERATED ALWAYS AS IDENTITY;
CREATE UNIQUE INDEX IF NOT EXISTS town_visit_public_id ON town_visit_codes(public_id);
CREATE TABLE IF NOT EXISTS friendly_towns (
 home text NOT NULL REFERENCES initial_town_imports(town_identity) ON DELETE CASCADE,
 destination text NOT NULL REFERENCES initial_town_imports(town_identity) ON DELETE CASCADE,
 slot smallint NOT NULL CHECK(slot BETWEEN 1 AND 20),
 saved_at timestamptz NOT NULL DEFAULT clock_timestamp(),
 PRIMARY KEY(home,destination), UNIQUE(home,slot), CHECK(home<>destination)
);
-- Tie an inbox decision to the exact invitation, even after cancel/resend.
ALTER TABLE friendly_towns ADD COLUMN IF NOT EXISTS request_id uuid NOT NULL DEFAULT gen_random_uuid();
CREATE UNIQUE INDEX IF NOT EXISTS friendly_town_request ON friendly_towns(request_id);
-- Earlier clients could submit an outgoing entry before reading their own code.
INSERT INTO town_visit_codes(town)
SELECT DISTINCT home FROM friendly_towns f
WHERE NOT EXISTS(SELECT 1 FROM town_visit_codes v WHERE v.town=f.home)
ON CONFLICT DO NOTHING;
CREATE INDEX IF NOT EXISTS friendly_town_destination ON friendly_towns(destination);
CREATE TABLE IF NOT EXISTS checkpoint_uploads (
 id uuid PRIMARY KEY,
 player uuid NOT NULL UNIQUE REFERENCES players(id),
 device uuid NOT NULL,
 town_identity text NOT NULL,
 fingerprint text NOT NULL,
 total_bytes integer NOT NULL CHECK(total_bytes BETWEEN 288 AND 4194304),
 received_bytes integer NOT NULL DEFAULT 0 CHECK(received_bytes BETWEEN 0 AND total_bytes),
 expires timestamptz NOT NULL,
 writer uuid,
 writer_expires timestamptz,
 revision bigint
);
ALTER TABLE checkpoint_uploads ADD COLUMN IF NOT EXISTS parent_revision bigint CHECK(parent_revision>0);
ALTER TABLE checkpoint_uploads ADD COLUMN IF NOT EXISTS card_container text;
ALTER TABLE checkpoint_uploads ADD COLUMN IF NOT EXISTS town_link_code text;
ALTER TABLE checkpoint_uploads ADD COLUMN IF NOT EXISTS replace_card boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS offline_town_checkpoints (
 player uuid PRIMARY KEY REFERENCES initial_town_imports(player),
 parent_revision bigint NOT NULL CHECK(parent_revision>0),
 revision bigint NOT NULL CHECK(revision=parent_revision+1),
 fingerprint text NOT NULL,
 save_commit bytea NOT NULL,
 save_records bytea[] NOT NULL CHECK(cardinality(save_records)=7)
);
CREATE INDEX IF NOT EXISTS checkpoint_uploads_expiry ON checkpoint_uploads(expires);
CREATE TABLE IF NOT EXISTS hosted_ground_changes (
 host uuid NOT NULL REFERENCES initial_town_imports(player) ON DELETE CASCADE,
 cell integer NOT NULL CHECK(cell BETWEEN 0 AND 15359),
 PRIMARY KEY(host,cell)
);
CREATE TABLE IF NOT EXISTS hosted_ground_removals (
 host uuid NOT NULL REFERENCES initial_town_imports(player) ON DELETE CASCADE,
 id uuid NOT NULL,
 guest uuid NOT NULL REFERENCES players(id),
 villager text NOT NULL,
 cell integer NOT NULL CHECK(cell BETWEEN 0 AND 15359),
 before integer[] NOT NULL CHECK(cardinality(before)=4),
 PRIMARY KEY(host,id), UNIQUE(host,cell)
);
CREATE TABLE IF NOT EXISTS hosted_tool_yields (
 host uuid NOT NULL REFERENCES initial_town_imports(player) ON DELETE CASCADE,
 resource integer NOT NULL,
 cell integer NOT NULL CHECK(cell BETWEEN 0 AND 15359),
 yield_bucket bigint NOT NULL,
 PRIMARY KEY(host,resource,cell)
);
CREATE TABLE IF NOT EXISTS checkpoint_upload_chunks (
 upload uuid NOT NULL REFERENCES checkpoint_uploads(id) ON DELETE CASCADE,
 position integer NOT NULL CHECK(position >= 0),
 payload bytea NOT NULL CHECK(octet_length(payload) BETWEEN 1 AND 16384),
 PRIMARY KEY(upload,position)
);
CREATE TABLE IF NOT EXISTS guest_placements (
 host uuid NOT NULL REFERENCES players(id),
 id uuid NOT NULL,
 guest uuid NOT NULL REFERENCES players(id),
 villager text NOT NULL,
 item int NOT NULL CHECK(item>0),
 x int NOT NULL,
 z int NOT NULL,
 rotation int NOT NULL CHECK(rotation BETWEEN 0 AND 3),
 room int NOT NULL CHECK(room>=0),
 owner_slot int NOT NULL,
 version int NOT NULL CHECK(version>0),
 PRIMARY KEY(host,id)
);
-- The authenticated local seat may stage its own placement for review.
ALTER TABLE guest_placements DROP CONSTRAINT IF EXISTS guest_placements_check;
ALTER TABLE guest_placements ADD COLUMN IF NOT EXISTS previous_location integer[] CHECK(
 previous_location IS NULL OR (cardinality(previous_location)=4 AND array_position(previous_location,NULL) IS NULL
  AND previous_location[1] BETWEEN 0 AND 127 AND previous_location[2] BETWEEN 0 AND 119
  AND previous_location[3] BETWEEN 0 AND 3 AND previous_location[4] BETWEEN 0 AND 43));
CREATE TABLE IF NOT EXISTS town_review_leases (
 host uuid PRIMARY KEY REFERENCES players(id),
 id uuid NOT NULL,
 device uuid NOT NULL,
 generation bigint NOT NULL,
 villager text NOT NULL,
 expires timestamptz NOT NULL
);
-- A lease and a monotonically increasing epoch fence every hosted worker.
-- Wire epochs are unsigned 32-bit; exhaustion fails closed rather than wraps.
CREATE SEQUENCE IF NOT EXISTS hosted_epoch AS bigint MAXVALUE 4294967295 NO CYCLE;
CREATE TABLE IF NOT EXISTS hosted_towns (
 host uuid PRIMARY KEY REFERENCES players(id), gate uuid NOT NULL,
 epoch bigint NOT NULL CHECK(epoch BETWEEN 1 AND 4294967295),
 worker uuid NOT NULL, expires timestamptz NOT NULL,
 cursor bigint NOT NULL DEFAULT 0 CHECK(cursor>=0),
 simulated_at bigint NOT NULL DEFAULT 0
);
ALTER TABLE hosted_towns ADD COLUMN IF NOT EXISTS world_cursor bigint NOT NULL DEFAULT 0;
ALTER TABLE hosted_towns ADD COLUMN IF NOT EXISTS ground_day integer NOT NULL DEFAULT -1;
CREATE TABLE IF NOT EXISTS hosted_actors (
 host uuid NOT NULL REFERENCES hosted_towns(host), player uuid NOT NULL REFERENCES players(id),
 slot integer NOT NULL CHECK(slot BETWEEN 0 AND 2), visit uuid NOT NULL,
 device uuid NOT NULL REFERENCES devices(id), generation bigint NOT NULL,
 connection uuid NOT NULL, room integer NOT NULL DEFAULT 0,
 joined_cursor bigint NOT NULL DEFAULT 0 CHECK(joined_cursor>=0),
 x real NOT NULL, z real NOT NULL, facing integer NOT NULL DEFAULT 0,
 expires timestamptz NOT NULL, updated timestamptz NOT NULL DEFAULT clock_timestamp(),
 PRIMARY KEY(host,player), UNIQUE(host,slot)
);
ALTER TABLE hosted_actors ADD COLUMN IF NOT EXISTS joined_cursor bigint NOT NULL DEFAULT 0 CHECK(joined_cursor>=0);
CREATE TABLE IF NOT EXISTS hosted_events (
 host uuid NOT NULL REFERENCES hosted_towns(host), cursor bigint NOT NULL CHECK(cursor>0),
 audience uuid REFERENCES players(id), kind integer NOT NULL,
 actor uuid REFERENCES players(id), payload bytea NOT NULL CHECK(octet_length(payload) BETWEEN 1 AND 4096),
 created timestamptz NOT NULL DEFAULT clock_timestamp(), PRIMARY KEY(host,cursor)
);
CREATE TABLE IF NOT EXISTS hosted_mutes (
 player uuid NOT NULL REFERENCES players(id), muted uuid NOT NULL REFERENCES players(id),
 PRIMARY KEY(player,muted), CHECK(player<>muted)
);
CREATE TABLE IF NOT EXISTS hosted_chat_evidence (
 host uuid NOT NULL REFERENCES hosted_towns(host), cursor bigint NOT NULL,
 actor uuid NOT NULL REFERENCES players(id), text varchar(128) NOT NULL,
 created timestamptz NOT NULL DEFAULT clock_timestamp(), PRIMARY KEY(host,cursor)
);
CREATE TABLE IF NOT EXISTS hosted_chat_audience (
 host uuid NOT NULL, cursor bigint NOT NULL, player uuid NOT NULL REFERENCES players(id), visit uuid NOT NULL,
 PRIMARY KEY(host,cursor,player,visit),
 FOREIGN KEY(host,cursor) REFERENCES hosted_chat_evidence(host,cursor) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS online_card_heads (
 player uuid PRIMARY KEY REFERENCES initial_town_imports(player), revision bigint NOT NULL CHECK(revision>0),
 fingerprint text NOT NULL, save_commit bytea NOT NULL,
 save_records bytea[] NOT NULL CHECK(cardinality(save_records)=7)
);
CREATE TABLE IF NOT EXISTS online_audit_checkpoints (
 player uuid PRIMARY KEY REFERENCES initial_town_imports(player) ON DELETE CASCADE,
 id uuid NOT NULL UNIQUE, town_identity text NOT NULL,
 parent_revision bigint NOT NULL CHECK(parent_revision>0), sequence integer NOT NULL CHECK(sequence>0),
 fingerprint text NOT NULL CHECK(length(fingerprint)=64), byte_count integer NOT NULL CHECK(byte_count>0),
 save_commit bytea NOT NULL, save_records bytea[] NOT NULL CHECK(cardinality(save_records)=7),
 promote_on_publish boolean NOT NULL, published boolean NOT NULL DEFAULT false
);
CREATE TABLE IF NOT EXISTS offline_resident_reviews (
 player uuid PRIMARY KEY REFERENCES players(id), id uuid NOT NULL UNIQUE,
 parent_revision bigint NOT NULL CHECK(parent_revision>0), fingerprint text NOT NULL,
 save_commit bytea NOT NULL, save_records bytea[] NOT NULL CHECK(cardinality(save_records)=7),
 approved integer NOT NULL DEFAULT 0 CHECK(approved BETWEEN 0 AND 1023),
 recipients text[] NOT NULL DEFAULT ARRAY['','','',''] CHECK(cardinality(recipients)=4),
 version integer NOT NULL DEFAULT 1 CHECK(version>0)
);
CREATE TABLE IF NOT EXISTS offline_ground_choices (
 player uuid NOT NULL REFERENCES offline_resident_reviews(player) ON DELETE CASCADE,
 review uuid NOT NULL,
 cell integer NOT NULL CHECK(cell BETWEEN 0 AND 15359),
 stamp text NOT NULL CHECK(length(stamp)=64),
 keep_online boolean NOT NULL,
 PRIMARY KEY(player,cell)
);
ALTER TABLE town_review_leases ADD COLUMN IF NOT EXISTS scene bytea CHECK(scene IS NULL OR octet_length(scene)<=98304);
ALTER TABLE town_review_leases ADD COLUMN IF NOT EXISTS publish_checkpoint boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS online_town_closures (
 player uuid PRIMARY KEY REFERENCES players(id), town_identity text NOT NULL,
 revision bigint NOT NULL CHECK(revision>0), fingerprint text NOT NULL
);
CREATE TABLE IF NOT EXISTS retired_online_towns (
 player uuid NOT NULL REFERENCES players(id), town_identity text PRIMARY KEY,
 save_commit bytea NOT NULL, save_records bytea[] NOT NULL CHECK(cardinality(save_records)=7),
 retired timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE TABLE IF NOT EXISTS online_travel (
 id uuid PRIMARY KEY, player uuid NOT NULL REFERENCES players(id), device uuid NOT NULL REFERENCES devices(id),
 town_identity text NOT NULL, profile integer NOT NULL CHECK(profile BETWEEN 0 AND 3),
 host uuid NOT NULL REFERENCES players(id), visit uuid NOT NULL,
 parent_revision bigint NOT NULL CHECK(parent_revision>0), fingerprint text NOT NULL,
 phase integer NOT NULL DEFAULT 0 CHECK(phase BETWEEN 0 AND 3),
 revision bigint, publication_fingerprint text, save_commit bytea,
 save_records bytea[] CHECK(save_records IS NULL OR cardinality(save_records)=7),
 created timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE UNIQUE INDEX IF NOT EXISTS one_online_travel ON online_travel(player) WHERE phase<3;
CREATE TABLE IF NOT EXISTS hosted_chat_limits (
 player uuid PRIMARY KEY REFERENCES players(id), started timestamptz NOT NULL, count integer NOT NULL
);
CREATE TABLE IF NOT EXISTS hosted_mail (
 id uuid PRIMARY KEY, host uuid NOT NULL REFERENCES players(id), sender uuid NOT NULL REFERENCES players(id),
 sender_identity text NOT NULL, recipient_identity text NOT NULL,
 recipient_profile integer NOT NULL CHECK(recipient_profile BETWEEN -1 AND 3),
 recipient_npc integer NOT NULL CHECK(recipient_npc BETWEEN -1 AND 5),
 body text NOT NULL CHECK(octet_length(body)<=4000), due bigint NOT NULL,
 delivered boolean NOT NULL DEFAULT false, replied boolean NOT NULL DEFAULT false,
 created timestamptz NOT NULL DEFAULT clock_timestamp()
);
ALTER TABLE hosted_mail ADD COLUMN IF NOT EXISTS returned boolean NOT NULL DEFAULT false;
ALTER TABLE hosted_mail ADD COLUMN IF NOT EXISTS next_attempt bigint;
ALTER TABLE hosted_mail ADD COLUMN IF NOT EXISTS claim_token uuid;
ALTER TABLE hosted_mail ADD COLUMN IF NOT EXISTS claim_expires timestamptz;
-- Backfill only the new nullable column. Restarts preserve retry schedules and
-- outstanding claims; the original delivery time still controls NPC replies.
UPDATE hosted_mail SET next_attempt=CASE
 WHEN delivered AND NOT returned AND recipient_npc>=0 THEN due+86400 ELSE due END
 WHERE next_attempt IS NULL;
ALTER TABLE hosted_mail ALTER COLUMN next_attempt SET NOT NULL;
ALTER TABLE hosted_mail ALTER COLUMN next_attempt SET DEFAULT 0;
CREATE INDEX IF NOT EXISTS hosted_mail_next_attempt ON hosted_mail(next_attempt,id) WHERE NOT replied;
CREATE TABLE IF NOT EXISTS hosted_jobs (
 id uuid PRIMARY KEY, host uuid NOT NULL REFERENCES players(id), player uuid NOT NULL REFERENCES players(id),
 villager text NOT NULL, profile integer NOT NULL CHECK(profile BETWEEN 0 AND 3),
 requester integer NOT NULL CHECK(requester BETWEEN 0 AND 5), target integer NOT NULL CHECK(target BETWEEN -1 AND 5),
 template integer NOT NULL CHECK(template BETWEEN 0 AND 11), item integer NOT NULL,
 phase integer NOT NULL CHECK(phase BETWEEN 0 AND 7), version integer NOT NULL DEFAULT 1 CHECK(version>0),
 accepted bigint NOT NULL, due bigint NOT NULL,
 parcel_pocket integer NOT NULL DEFAULT -1 CHECK(parcel_pocket BETWEEN -1 AND 29),
 borrowers integer NOT NULL DEFAULT 0 CHECK(borrowers BETWEEN 0 AND 2),
 previous_target integer NOT NULL DEFAULT -1, reward_identity text,
 created timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE UNIQUE INDEX IF NOT EXISTS one_hosted_offer ON hosted_jobs(host,player,villager,requester) WHERE phase=0;
ALTER TABLE hosted_jobs ADD COLUMN IF NOT EXISTS requester_identity text;
ALTER TABLE hosted_jobs ADD COLUMN IF NOT EXISTS target_identity text;
CREATE UNIQUE INDEX IF NOT EXISTS one_hosted_favor_resident ON hosted_jobs(host,requester) WHERE template>=5 AND phase BETWEEN 1 AND 4;
CREATE UNIQUE INDEX IF NOT EXISTS one_hosted_favor_type ON hosted_jobs(host,template) WHERE template>=5 AND phase BETWEEN 1 AND 4;
CREATE TABLE IF NOT EXISTS hosted_job_conversations (
 host uuid NOT NULL REFERENCES players(id), player uuid NOT NULL REFERENCES players(id),
 npc integer NOT NULL CHECK(npc BETWEEN 0 AND 5), expires timestamptz NOT NULL,
 PRIMARY KEY(host,player)
);
ALTER TABLE hosted_job_conversations ADD COLUMN IF NOT EXISTS npc_identity text;
-- Online receipts never allocate from a card's local job-ID counter while
-- that card can be played offline. Their issuer namespace is disjoint.
CREATE TABLE IF NOT EXISTS hosted_identity (
 id integer PRIMARY KEY CHECK(id=1), issuer text NOT NULL UNIQUE
 CHECK(issuer ~ '^[0-9A-F]{16}$' AND issuer<>'0000000000000000')
);
CREATE SEQUENCE IF NOT EXISTS hosted_identity_counter AS bigint NO CYCLE;
CREATE TABLE IF NOT EXISTS hosted_personal_calendar (
 player uuid PRIMARY KEY REFERENCES players(id), day integer NOT NULL, month integer NOT NULL
);

CREATE TABLE IF NOT EXISTS hosted_npc_authorities (
 id uuid PRIMARY KEY,
 home uuid NOT NULL REFERENCES players(id),
 town_identity varchar(16) NOT NULL,
 status text NOT NULL CHECK(status IN ('prepared','active','released')),
 prepared_revision bigint NOT NULL CHECK(prepared_revision>=1),
 device uuid REFERENCES devices(id),
 activated_at timestamptz,
 released_at timestamptz,
 CHECK(status<>'active' OR (device IS NOT NULL AND activated_at IS NOT NULL)),
 CHECK((status='released')=(released_at IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS one_hosted_npc_authority ON hosted_npc_authorities(home) WHERE status<>'released';

CREATE TABLE IF NOT EXISTS hosted_npc_visit_decisions (
 home uuid NOT NULL REFERENCES players(id),
 host uuid NOT NULL REFERENCES players(id),
 home_town varchar(16) NOT NULL,
 host_town varchar(16) NOT NULL,
 visit_day bigint NOT NULL CHECK(visit_day>0),
 PRIMARY KEY(home,host,home_town,host_town,visit_day), CHECK(home<>host)
);

CREATE TABLE IF NOT EXISTS hosted_npc_visits (
 id uuid PRIMARY KEY,
 home uuid NOT NULL REFERENCES players(id),
 host uuid NOT NULL REFERENCES players(id),
 authority uuid NOT NULL REFERENCES hosted_npc_authorities(id),
 gate uuid NOT NULL,
 home_town varchar(16) NOT NULL,
 host_town varchar(16) NOT NULL,
 npc_slot integer NOT NULL CHECK(npc_slot BETWEEN 0 AND 4),
 npc_town varchar(16) NOT NULL,
 npc_serial varchar(16) NOT NULL,
 name varchar(24) NOT NULL CHECK(length(name)>0),
 catchphrase varchar(32) NOT NULL,
 species integer NOT NULL CHECK(species>=0),
 outfit integer NOT NULL CHECK(outfit>=0),
 departure timestamptz NOT NULL,
 return_at timestamptz NOT NULL CHECK(return_at>departure AND return_at<=departure+interval '24 hours'),
 ended_at timestamptz,
 ending_reason varchar(16),
 return_notified boolean NOT NULL DEFAULT false,
 actor_pose integer[] CHECK(cardinality(actor_pose)=9),
 CHECK(home<>host),
 CHECK((ended_at IS NULL)=(ending_reason IS NULL))
);
ALTER TABLE hosted_npc_visits ADD COLUMN IF NOT EXISTS overnight_seat integer CHECK(overnight_seat BETWEEN 1 AND 2);
ALTER TABLE hosted_npc_visits ALTER COLUMN authority DROP NOT NULL;
ALTER TABLE hosted_npc_visits ALTER COLUMN gate DROP NOT NULL;
DROP INDEX IF EXISTS one_active_npc_visit_per_home;
CREATE UNIQUE INDEX IF NOT EXISTS one_active_scheduled_npc_visit_per_home ON hosted_npc_visits(home)
 WHERE ended_at IS NULL AND overnight_seat IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS one_overnight_npc_visit_per_seat ON hosted_npc_visits(home,home_town,return_at,overnight_seat)
 WHERE overnight_seat IS NOT NULL;
ALTER TABLE hosted_npc_visits ADD COLUMN IF NOT EXISTS commerce_progress integer[] CHECK(cardinality(commerce_progress)=8);
CREATE INDEX IF NOT EXISTS active_hosted_npc_visits ON hosted_npc_visits(host,return_at) WHERE ended_at IS NULL;
CREATE INDEX IF NOT EXISTS hosted_npc_return_notices ON hosted_npc_visits(ended_at,id)
 WHERE ended_at IS NOT NULL AND NOT return_notified;

-- A completed NPC trip supplies one immutable public scene to all its recipients.
ALTER TABLE hosted_npc_visits ADD COLUMN IF NOT EXISTS postcard_scene bytea;
ALTER TABLE visits ADD COLUMN IF NOT EXISTS postcard_town varchar(16);
CREATE TABLE IF NOT EXISTS travel_postcards (
 trip uuid NOT NULL REFERENCES hosted_npc_visits(id),
 recipient varchar(33) NOT NULL,
 home uuid NOT NULL REFERENCES players(id),
 home_town varchar(16) NOT NULL,
 town_name text NOT NULL,
 message text NOT NULL,
 sent_at timestamptz NOT NULL,
 PRIMARY KEY(trip,recipient)
);
CREATE INDEX IF NOT EXISTS travel_postcards_inbox ON travel_postcards(home,home_town,recipient,sent_at DESC,trip DESC);

-- No historical sync clock exists. Give pre-migration towns a full grace period.
ALTER TABLE initial_town_imports ADD COLUMN IF NOT EXISTS last_synced_at timestamptz NOT NULL DEFAULT now();
CREATE INDEX IF NOT EXISTS town_sync_age ON initial_town_imports(last_synced_at);
-- Only accepted card publications count. Reads can lazily create a head, and
-- hosted simulation advances the player revision even with the console off.
CREATE OR REPLACE FUNCTION record_card_sync() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
 UPDATE initial_town_imports SET last_synced_at=clock_timestamp() WHERE player=NEW.player;
 RETURN NEW;
END;
$$;
CREATE OR REPLACE TRIGGER card_sync AFTER UPDATE OF revision ON online_card_heads
 FOR EACH ROW WHEN (NEW.revision>OLD.revision) EXECUTE FUNCTION record_card_sync();
