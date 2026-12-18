"""Restore only missing people still referenced by media after a Clean Database run."""

import argparse
import hashlib
import json
import sqlite3
from contextlib import closing
from pathlib import Path


RELATIONSHIPS = (
    ("actorlinkmovie", "idActor", "movie", "idMovie"),
    ("actorlinktvshow", "idActor", "tvshow", "idShow"),
    ("actorlinkepisode", "idActor", "episode", "idEpisode"),
    ("directorlinkmovie", "idDirector", "movie", "idMovie"),
    ("directorlinktvshow", "idDirector", "tvshow", "idShow"),
    ("directorlinkepisode", "idDirector", "episode", "idEpisode"),
    ("writerlinkmovie", "idWriter", "movie", "idMovie"),
    ("writerlinkepisode", "idWriter", "episode", "idEpisode"),
    ("gueststarlinkepisode", "idActor", "episode", "idEpisode"),
    ("creatorlinktvshow", "idActor", "tvshow", "idShow"),
)
PERSON_COLUMNS = "idActor,strActor,strThumb,strIMDB,strTMDB"


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def check_closed_database(path):
    if not path.is_file():
        raise RuntimeError(f"Database missing: {path}")
    for suffix in ("-wal", "-shm", "-journal"):
        if Path(str(path) + suffix).exists():
            raise RuntimeError("Database sidecar present. Close Ember before recovery.")


def readonly(path):
    check_closed_database(path)
    return sqlite3.connect(path.as_uri() + "?mode=ro&immutable=1", uri=True)


def integrity(database):
    if database.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
        raise RuntimeError("Database integrity check failed")


def referenced_ids(database):
    result = set()
    for table, person, parent, key in RELATIONSHIPS:
        query = (
            f"SELECT DISTINCT l.{person} FROM {table} l "
            f"JOIN {parent} p ON p.{key}=l.{key} WHERE l.{person} IS NOT NULL"
        )
        result.update(row[0] for row in database.execute(query))
    return result


def recovery_rows(database, backup):
    current = {row[0] for row in database.execute("SELECT idActor FROM actors")}
    missing = referenced_ids(database) - current
    people = [
        row for row in backup.execute(f"SELECT {PERSON_COLUMNS} FROM actors ORDER BY idActor")
        if row[0] in missing
    ]
    restored_ids = {row[0] for row in people}
    images = [
        row for row in backup.execute(
            "SELECT art_id,media_id,media_type,type,url FROM art "
            "WHERE media_type IN ('actor','artist','writer','director') ORDER BY art_id"
        )
        if row[1] in restored_ids
    ]
    return people, images, missing - restored_ids


def check_plan(plan, people, images, unrecoverable):
    if [row[0] for row in people] != plan["person_ids"]:
        raise RuntimeError("Recoverable person IDs differ from the validated plan")
    if [row[0] for row in images] != plan["art_ids"]:
        raise RuntimeError("Recoverable artwork IDs differ from the validated plan")
    if len(unrecoverable) != plan["preexisting_missing_ids"]:
        raise RuntimeError("Previously missing person count differs from the validated plan")


def recover(database, people, images):
    # All rows are inserted by original ID. Existing metadata is never overwritten.
    database.executemany(f"INSERT INTO actors({PERSON_COLUMNS}) VALUES(?,?,?,?,?)", people)
    for image in images:
        existing = database.execute(
            "SELECT art_id,media_id,media_type,type,url FROM art WHERE art_id=?", (image[0],)
        ).fetchone()
        if existing is not None:
            if existing != image:
                raise RuntimeError("Artwork ID collision; transaction must be reviewed")
            continue
        duplicate = database.execute(
            "SELECT 1 FROM art WHERE media_id=? AND media_type=? AND type IS ? AND url IS ?",
            image[1:],
        ).fetchone()
        if duplicate is None:
            database.execute(
                "INSERT INTO art(art_id,media_id,media_type,type,url) VALUES(?,?,?,?,?)", image
            )
    for person in people:
        saved = database.execute(
            f"SELECT {PERSON_COLUMNS} FROM actors WHERE idActor=?", (person[0],)
        ).fetchone()
        if saved != person:
            raise RuntimeError("Restored person differs from backup")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--database", required=True, type=Path)
    parser.add_argument("--plan", required=True, type=Path)
    parser.add_argument("--prepare-from", type=Path, metavar="PRE_CLEAN_DATABASE")
    parser.add_argument("--apply", action="store_true", help="Commit the validated recovery")
    args = parser.parse_args()
    database_path = args.database.resolve()
    check_closed_database(database_path)

    if args.prepare_from:
        if args.apply:
            parser.error("Plan preparation and application are separate operations")
        backup_path = args.prepare_from.resolve()
        if backup_path == database_path:
            parser.error("Backup and target must be different databases")
        with closing(readonly(database_path)) as database, closing(readonly(backup_path)) as backup:
            integrity(database)
            integrity(backup)
            people, images, unrecoverable = recovery_rows(database, backup)
        plan = {
            "backup": str(backup_path),
            "backup_sha256": sha256(backup_path),
            "target_sha256": sha256(database_path),
            "person_ids": [row[0] for row in people],
            "art_ids": [row[0] for row in images],
            "preexisting_missing_ids": len(unrecoverable),
        }
        with args.plan.open("x", encoding="utf-8") as stream:
            json.dump(plan, stream, indent=2)
        print(f"Plan prepared: {len(people)} people, {len(images)} artwork records; "
              f"{len(unrecoverable)} previously missing IDs outside this backup")
        return

    plan = json.loads(args.plan.read_text(encoding="utf-8"))
    backup_path = Path(plan["backup"]).resolve()
    if database_path == backup_path:
        raise RuntimeError("Backup and target must be different databases")
    if sha256(backup_path) != plan["backup_sha256"]:
        raise RuntimeError("Pre-clean backup hash differs from the recovery plan")
    if sha256(database_path) != plan["target_sha256"]:
        raise RuntimeError("Target database changed since validation; prepare and review a new plan")

    with closing(readonly(backup_path)) as backup:
        if not args.apply:
            with closing(readonly(database_path)) as database:
                people, images, unrecoverable = recovery_rows(database, backup)
                check_plan(plan, people, images, unrecoverable)
            print(f"Dry run: {len(people)} people and {len(images)} artwork records; no writes")
            return

        # A reserved write lock prevents concurrent writers during validation and recovery.
        with closing(sqlite3.connect(database_path.as_uri() + "?mode=rw", uri=True, isolation_level=None)) as database:
            database.execute("BEGIN IMMEDIATE")
            try:
                if sha256(database_path) != plan["target_sha256"]:
                    raise RuntimeError("Target database changed before recovery acquired its lock")
                people, images, unrecoverable = recovery_rows(database, backup)
                check_plan(plan, people, images, unrecoverable)
                recover(database, people, images)
                remaining_people, _, remaining_missing = recovery_rows(database, backup)
                if remaining_people or remaining_missing != unrecoverable:
                    raise RuntimeError("Person reference verification failed")
                integrity(database)
                database.execute("COMMIT")
            except BaseException:
                if database.in_transaction:
                    database.execute("ROLLBACK")
                raise
        print(f"Committed recovery of {len(people)} people; SQLite integrity ok. "
              f"{len(unrecoverable)} preexisting missing IDs remain.")
        print(f"Recovered database SHA-256: {sha256(database_path)}")


if __name__ == "__main__":
    main()
