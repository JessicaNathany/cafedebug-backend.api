#!/usr/bin/env bash
set -Eeuo pipefail
umask 077

usage() {
    printf 'Usage: bash %s [--apply-local] [--media-csv /path/to/verified-media.csv]\n' "$0"
    printf '       bash %s [--apply-local] --resume /path/to/cafedebug-migration.directory\n' "$0"
}

die() {
    printf '%s\n' "$*" >&2
    exit 1
}

media_csv=''
resume_dir=''
apply_local=false
while [[ $# -gt 0 ]]; do
    case "$1" in
        --help) usage; exit 0 ;;
        --apply-local) apply_local=true; shift ;;
        --media-csv) [[ $# -ge 2 && -f "$2" ]] || die 'Provide the path to a verified media CSV.'
                     media_csv="$(cd "$(dirname "$2")" && pwd -P)/$(basename "$2")"
                     shift 2 ;;
        --resume) [[ $# -ge 2 && -d "$2" ]] || die 'Provide the private directory from the paused migration.'
                  resume_dir=$(cd "$2" && pwd -P)
                  shift 2 ;;
        *) usage >&2; exit 2 ;;
    esac
done
[[ -z "$resume_dir" || -z "$media_csv" ]] || die 'A resumed migration uses the saved media CSV.'

script_dir=$(cd "$(dirname "$0")" && pwd -P)
script_path="$script_dir/$(basename "$0")"
migrations="$script_dir/../../debug-automation/database/mysql/cafedebugdb/migrations"
cd "$migrations/production"
for command in docker python3 less; do
    command -v "$command" >/dev/null || die "Required command is missing: $command"
done
[[ -t 0 && -t 1 ]] || die 'Run this script in a terminal so you can review the SQL and confirm cutover.'

source_db='cafedebug-mysql-local'
if [[ -n "$resume_dir" ]]; then
    private="$resume_dir"
    [[ "${private##*/}" =~ ^cafedebug-migration\.[[:alnum:]]{8}$ ]] || die 'Expected a directory created by this script.'
else
    private=$(mktemp -d "${TMPDIR:-/tmp}/cafedebug-migration.XXXXXXXX")
fi
restore_db="cafedebug_catalog_test_${private##*.}"
target_db="$restore_db"
trap 'printf "Stopped at line %s. Review the logs in %s before retrying.\n" "$LINENO" "$private" >&2' ERR

mysql_local() {
    docker exec -i cafedebugdb sh -c '
        MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql --no-defaults --protocol=SOCKET -uroot \
          --default-character-set=utf8mb4 --batch --raw --skip-column-names --skip-reconnect "$@"
    ' sh "$@"
}

mysql_target() {
    mysql_local --database="$target_db" "$@"
}

dump_local() {
    docker exec cafedebugdb sh -c '
        MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysqldump --no-defaults --protocol=SOCKET -uroot \
          --single-transaction --no-tablespaces --skip-comments --order-by-primary \
          --set-gtid-purged=OFF "$1"
    ' sh "$1"
}

review_file() {
    less "$1" </dev/tty >/dev/tty
}

apply_phase() {
    local phase=$1 output=$2
    printf 'Applying %s on %s\n' "$phase" "$target_db"
    mysql_target < "$private/phase-$phase.sql" > "$private/$output.tsv"
}

run_phase() {
    local phase=$1 output=${2:-$1}
    python3 -B assemble.py "$phase" "$private"
    printf 'Reviewing %s. Press q to continue.\n' "$phase"
    review_file "$private/phase-$phase.sql"
    apply_phase "$phase" "$output"
}

catalog_snapshot() {
    mysql_target <<'SQL'
SELECT JSON_ARRAY(Id, `Key`) FROM Category ORDER BY Id;
SELECT JSON_ARRAY(Id, Slug, AudioUrl, DurationSeconds) FROM Episode ORDER BY Id;
SQL
}

legacy_snapshot() {
    mysql_target <<'SQL'
SELECT JSON_ARRAY(Id, Name, CreatedAt, UpdatedAt) FROM Category ORDER BY Id;
SELECT JSON_ARRAY(Id, Title, Description, ShortDescription, Url, ImageUrl, PublishedAt,
                  Tags, CreatedAt, UpdatedAt, Status, Number, CategoryId, `View`, `Like`,
                  CreatedBy, UpdatedBy) FROM Episode ORDER BY Id;
SQL
}

finish_cutover() {
    local confirmation saved_target
    [[ ! -e "$private/phase-cutover.sql" && ! -e "$private/phase-verify.sql" ]] ||
        die 'A cutover batch already exists. Inspect the schema and logs before proceeding.'
    [[ -s "$private/legacy-pre-cutover.tsv" && -s "$private/catalog-1.tsv" && -s "$private/stage.sql" ]] ||
        die 'This migration did not reach the cutover confirmation.'
    IFS= read -r saved_target < "$private/settings.sql"
    [[ "$saved_target" == "SET @expected_database = '$target_db', @expected_server_uuid = "* ]] ||
        die 'The saved migration settings refer to a different schema.'
    cmp "$private/legacy-before.tsv" "$private/legacy-pre-cutover.tsv"
    cmp "$private/guest-map-1.tsv" "$private/guest-map-2.tsv"
    legacy_snapshot > "$private/legacy-cutover-check.tsv"
    cmp "$private/legacy-before.tsv" "$private/legacy-cutover-check.tsv"
    catalog_snapshot > "$private/catalog-cutover-check.tsv"
    cmp "$private/catalog-1.tsv" "$private/catalog-cutover-check.tsv"
    mysql_target --execute='SELECT Ref, Id FROM GuestImport ORDER BY Ref' > "$private/guest-map-cutover-check.tsv"
    cmp "$private/guest-map-1.tsv" "$private/guest-map-cutover-check.tsv"

    printf 'Keep readers and writers disconnected from %s.\n' "$target_db"
    while :; do
        printf 'Type %s to drop its legacy guest columns, or press Enter to pause: ' "$target_db"
        read -r confirmation || confirmation=''
        if [[ "$confirmation" == "$target_db" ]]; then
            break
        fi
        if [[ -z "$confirmation" ]]; then
            printf 'Paused before cutover. To resume, run:\n  bash %q' "$script_path"
            if $apply_local; then printf ' --apply-local'; fi
            printf ' --resume %q\n' "$private"
            return 0
        fi
        printf 'Enter the full schema name to confirm.\n'
    done

    printf '%s\n' 'SET @readers_drained = 1, @map_exported = 1;' >> "$private/settings.sql"
    run_phase cutover
    run_phase verify
    legacy_snapshot > "$private/legacy-after.tsv"
    cmp "$private/legacy-before.tsv" "$private/legacy-after.tsv"
    catalog_snapshot > "$private/catalog-after.tsv"
    cmp "$private/catalog-1.tsv" "$private/catalog-after.tsv"

    printf 'Migration verified on %s. Backup, logs, and verification results are in %s.\n' "$target_db" "$private"
    review_file "$private/verify.tsv"
}

if [[ -n "$resume_dir" ]]; then
    if $apply_local; then target_db="$source_db"; fi
    printf 'Resuming %s using %s\n' "$target_db" "$private"
    finish_cutover
    exit 0
fi

printf 'Backup restore schema: %s\nPrivate logs and backups: %s\n' "$restore_db" "$private"
server_uuid=$(mysql_local --execute='SELECT @@server_uuid')
[[ "$server_uuid" =~ ^[[:xdigit:]-]{36}$ ]] || die 'Unexpected local MySQL server UUID.'
dump_local "$source_db" > "$private/original.sql"
mysql_local --execute="CREATE DATABASE \`$restore_db\` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci"
mysql_target < "$private/original.sql"
dump_local "$restore_db" > "$private/restored.sql"
cmp "$private/original.sql" "$private/restored.sql"

# Check the existing 001 expansion before skipping it.
expanded=$(mysql_target <<'SQL'
SELECT COUNT(*) = 6
   AND NOT EXISTS (SELECT 1 FROM information_schema.COLUMNS
                   WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Episode' AND COLUMN_NAME = 'Version')
   AND NOT EXISTS (SELECT 1 FROM information_schema.TABLES
                   WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN ('Guest', 'EpisodeGuest', 'GuestImport'))
FROM information_schema.COLUMNS
WHERE TABLE_SCHEMA = DATABASE() AND IS_NULLABLE = 'YES' AND (
    (TABLE_NAME = 'Category' AND COLUMN_NAME = 'Key' AND COLUMN_TYPE = 'varchar(50)')
    OR (TABLE_NAME = 'Episode' AND (
        (COLUMN_NAME IN ('Slug', 'GuestName') AND COLUMN_TYPE = 'varchar(150)')
        OR (COLUMN_NAME IN ('AudioUrl', 'GuestAvatarUrl') AND COLUMN_TYPE = 'varchar(2000)')
        OR (COLUMN_NAME = 'DurationSeconds' AND COLUMN_TYPE = 'int')
    ))
);
SQL
)
[[ "$expanded" == 1 ]] || die 'Expected the already-expanded local catalog before version and guest migration.'

if $apply_local; then
    printf 'Verified the backup in %s. Stop the API and other clients of %s.\n' "$restore_db" "$source_db"
    printf 'Type %s to begin migrating the original local schema: ' "$source_db"
    read -r confirmation
    [[ "$confirmation" == "$source_db" ]] || die 'Stopped before modifying the original schema.'
    dump_local "$source_db" > "$private/local-before-apply.sql"
    cmp -s "$private/original.sql" "$private/local-before-apply.sql" ||
        die 'The original schema changed after the backup. Keep clients stopped and start a fresh run.'
    target_db="$source_db"
fi

corrected=$(mysql_target <<'SQL'
UPDATE Episode
SET Status = 'published', UpdatedAt = UpdatedAt
WHERE Id = 117 AND `Number` = 118 AND BINARY Title = '#115 Desenvolvimento Seguro'
  AND PublishedAt = '2023-03-13 07:10:00' AND BINARY Status = '7';
SELECT ROW_COUNT();
SQL
)
printf 'Episode 117 status corrections on %s: %s\n' "$target_db" "$corrected"
mysql_target < 00-preflight.sql > "$private/preflight.tsv"
episodes=$(mysql_target --execute='SELECT COUNT(*) FROM Episode')
[[ "$episodes" =~ ^[1-9][0-9]*$ ]] || die 'Expected a nonempty episode catalog.'
printf 'Review the preflight for %s on server %s with %s episodes.\n' "$target_db" "$server_uuid" "$episodes"
review_file "$private/preflight.tsv"

cat > "$private/settings.sql" <<SQL
SET @expected_database = '$target_db', @expected_server_uuid = '$server_uuid', @expected_episodes = $episodes;
SET @backup_verified = 1, @writers_paused = 1, @defer_playback = 1;
SET @readers_drained = 0, @map_exported = 0;
SQL
legacy_snapshot > "$private/legacy-before.tsv"

mysql_target < ../003-episode-guests/00-inventory.sql > "$private/inventory.jsonl"
printf '%s\n' '{"profiles":{},"episodes":{}}' > "$private/decisions.json"
python3 -B ../003-episode-guests/review.py \
    "$private/inventory.jsonl" "$private/decisions.json" "$private/report.json"
python3 -B ../003-episode-guests/stage.py "$private/report.json" > "$private/stage.sql"

mysql_target --execute='SELECT JSON_OBJECT("kind","category","id",Id,"name",Name,"key",`Key`) FROM Category ORDER BY Id' \
    > "$private/categories.jsonl"
mysql_target --execute='SELECT JSON_OBJECT("kind","episode","id",Id,"number",Number,"title",Title,"slug",Slug) FROM Episode ORDER BY Id' \
    > "$private/episodes.jsonl"
if [[ -n "$media_csv" ]]; then
    cp "$media_csv" "$private/media.csv"
else
    printf '%s\n' 'id,audio_url,duration_seconds' > "$private/media.csv"
fi
python3 -B ../001-public-episode-catalog/prepare-backfill.py \
    "$private/categories.jsonl" "$private/episodes.jsonl" "$private/media.csv" > "$private/backfill.sql"

run_phase backfill backfill-1
catalog_snapshot > "$private/catalog-1.tsv"
apply_phase backfill backfill-2
catalog_snapshot > "$private/catalog-2.tsv"
cmp "$private/catalog-1.tsv" "$private/catalog-2.tsv"
cmp "$private/backfill-1.tsv" "$private/backfill-2.tsv"
run_phase defer
run_phase versions

run_phase guest-tables
mysql_target --execute='SHOW CREATE TABLE Guest; SHOW CREATE TABLE EpisodeGuest;' > "$private/guest-tables-schema.tsv"
review_file "$private/guest-tables-schema.tsv"
run_phase import guest-map-1
apply_phase import guest-map-2
cmp "$private/guest-map-1.tsv" "$private/guest-map-2.tsv"
legacy_snapshot > "$private/legacy-pre-cutover.tsv"
cmp "$private/legacy-before.tsv" "$private/legacy-pre-cutover.tsv"

finish_cutover
