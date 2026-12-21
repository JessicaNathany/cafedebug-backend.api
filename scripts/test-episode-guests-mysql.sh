#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
schema="${CAFEDEBUG_SCHEMA:-../debug-automation/database/mysql/cafedebugdb/cafedebug-mysql-create-table.sql}"
test -f "$schema" || { echo "Missing fresh schema at $schema" >&2; exit 1; }
export MYSQL_ROOT_PASSWORD="$(openssl rand -hex 24)"
container="$(docker run --rm -d -p 127.0.0.1::3306 -e MYSQL_ROOT_PASSWORD -e MYSQL_DATABASE=episode_guest_tests mysql:8.0)"
trap 'docker rm -f "$container" >/dev/null' EXIT
mysql_fixture() {
    docker exec -i "$container" sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql --protocol=TCP -h127.0.0.1 -uroot episode_guest_tests'
}
for attempt in {1..60}; do
    if mysql_fixture <<< 'SELECT 1' >/dev/null 2>&1; then break; fi
    sleep 1
done
mysql_fixture < "$schema"
mysql_fixture <<< 'SELECT VERSION(), @@SESSION.sql_mode, @@collation_database, @@default_storage_engine;'
port="$(docker port "$container" 3306/tcp)"
export CAFEDEBUG_GUEST_TEST_DB="Server=127.0.0.1;Port=${port##*:};Database=episode_guest_tests;User=root;Password=$MYSQL_ROOT_PASSWORD"
dotnet test cafedebug-backend.api.sln -c Release --no-restore --nologo --filter 'FullyQualifiedName~GuestMySqlTests&FullyQualifiedName!~DeferredPlayback&FullyQualifiedName!~DatabaseReadiness_WhenCatalogIsIncompatible' --logger 'console;verbosity=detailed'
# Exercise the temporary migration schema only inside this disposable database.
mysql_fixture <<< 'ALTER TABLE Episode MODIFY AudioUrl VARCHAR(2000) NULL, MODIFY DurationSeconds INT NULL, ALGORITHM=COPY, LOCK=SHARED;'
dotnet test cafedebug-backend.api.sln -c Release --no-build --no-restore --nologo --filter 'FullyQualifiedName~GuestMySqlTests.DeferredPlayback' --logger 'console;verbosity=detailed'

check_incompatible_catalog() {
    CAFEDEBUG_INCOMPATIBLE_CATALOG_FIXTURE=1 dotnet test cafedebug-backend.api.sln \
        -c Release --no-build --no-restore --nologo \
        --filter 'FullyQualifiedName~GuestMySqlTests.DatabaseReadiness_WhenCatalogIsIncompatible' \
        --logger 'console;verbosity=detailed'
}

mysql_fixture <<< 'ALTER TABLE Episode ADD GuestName VARCHAR(150) NULL;'
check_incompatible_catalog
mysql_fixture <<< 'ALTER TABLE Episode DROP COLUMN GuestName, DROP INDEX ft_episode_title_description;'
check_incompatible_catalog
mysql_fixture <<< 'ALTER TABLE Episode ADD FULLTEXT INDEX ft_episode_title_description (Title, Description);'
mysql_fixture <<< 'ALTER TABLE Episode RENAME COLUMN Version TO LegacyVersion;'
check_incompatible_catalog
