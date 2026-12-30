#!/bin/sh
# Makes xlines_app, the database role the desk and the worker connect as, and gives it the desk's
# tables. Run by the db-role service at every `docker compose up`, and after a restore; running it
# again changes nothing.
#
# Why: the image's POSTGRES_USER (lineops) is a superuser, and a superuser can run programs on the
# database server and read its files. The desk needs neither. xlines_app owns the public schema and
# what is in it, because migrations alter tables, and nothing else. Postgres does not let its first
# superuser be demoted, so the desk gets a role of its own; lineops stays for backups, restores and
# the developer's scripts.
#
# Ownership is given out object by object: REASSIGN OWNED refuses the first superuser. Every run
# also picks up what a restore or a host-side `dotnet run` made as lineops since the last one.
#
# Reads PGHOST, PGUSER, PGDATABASE and PGPASSWORD as psql does, and APP_DB_PASSWORD.
set -eu

: "${APP_DB_PASSWORD:?set APP_DB_PASSWORD}"
if [ "$APP_DB_PASSWORD" = "${PGPASSWORD:-}" ]; then
    echo "db-role: APP_DB_PASSWORD must not be POSTGRES_PASSWORD, or the desk holds the superuser's password." >&2
    exit 1
fi

# The password is read from the environment by psql itself (\getenv), so it is never an argument.
psql -X -q -v ON_ERROR_STOP=1 <<'SQL'
\getenv app_password APP_DB_PASSWORD
SET client_min_messages = warning;
BEGIN;
SELECT 'CREATE ROLE xlines_app' WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'xlines_app') \gexec
ALTER ROLE xlines_app WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS PASSWORD :'app_password';
SELECT format('GRANT CONNECT, TEMPORARY ON DATABASE %I TO xlines_app', current_database()) \gexec
ALTER SCHEMA public OWNER TO xlines_app;

-- Tables, partitions and views. A table takes its indexes and its own sequences with it; a
-- sequence no column owns is moved by itself.
SELECT format('ALTER %s %I.%I OWNER TO xlines_app',
              CASE c.relkind WHEN 'v' THEN 'VIEW' WHEN 'm' THEN 'MATERIALIZED VIEW' WHEN 'S' THEN 'SEQUENCE' ELSE 'TABLE' END,
              n.nspname, c.relname)
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'S')
  AND c.relowner <> 'xlines_app'::regrole
  AND NOT (c.relkind = 'S' AND EXISTS (
        SELECT 1 FROM pg_depend d
        WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype IN ('a', 'i')))
ORDER BY c.relkind = 'S', c.oid \gexec

SELECT format('ALTER ROUTINE %s OWNER TO xlines_app', p.oid::regprocedure)
FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname = 'public' AND p.proowner <> 'xlines_app'::regrole \gexec
COMMIT;
SQL
echo "db-role: xlines_app is ready."
