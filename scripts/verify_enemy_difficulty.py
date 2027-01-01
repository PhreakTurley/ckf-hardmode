"""Independently verify enemy armor, PL1-20 rosters and surgical corrections.

Every official row is compared with an independently evaluated target. The
verifier checks armor, the roster policy, Rule82, and the live surgical document.
"""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from contextlib import closing
import csv
from decimal import Decimal, ROUND_HALF_EVEN
import hashlib
import json
import math
import re
from pathlib import Path
import sqlite3

from static_data import StaticData, DEFAULT_DB, quote, integer_text
from export_enemy_difficulty import (CONFIG, PROJECT, FIXES_FILE, ROSTER_ROOT, roster_module,
                                    FIRST_ARMOR_ID, FIRST_ROSTER_ID, LAST_ENEMY_ID, security_card_descriptions)


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def verify(sql_path, data_path=DEFAULT_DB, config_dir=CONFIG, native_integrity=False):
    sql_bytes = sql_path.read_bytes()
    roster_path = ROSTER_ROOT / "prepared/_data/data.sql"
    roster_bytes = roster_path.read_bytes()
    # This verifier reconstructs roster rules independently of the planner.
    # Composing its exact output below also checks every merged member id/cell.
    scaling_verifier = roster_module("verify_prepared")
    roster_check = scaling_verifier.verify(data_path, roster_path)
    policy_path = ROSTER_ROOT / "source_content/policy.json"
    policy_bytes = policy_path.read_bytes()
    policy = json.loads(policy_bytes)
    require(roster_check["sql_sha256"] == hashlib.sha256(roster_bytes).hexdigest(), "Roster input moved during verification")
    locale = json.loads(sql_path.with_name("en-US.json").read_bytes())
    fixes = json.loads((config_dir.parent / FIXES_FILE).read_bytes())
    require(fixes.get("format") == 1 and not set(fixes) - {"format", "basis", "updates", "clones", "rules"}, "Unsupported enemy authoring format")
    require(not fixes.get("clones"), "Surgical clones are disabled; use native pointers")
    conn = sqlite3.connect(":memory:")
    counts = Counter()
    try:
        with StaticData(data_path) as db:
            db.connection.backup(conn)
            schema = db.connection.execute("SELECT type,name,tbl_name,sql FROM sqlite_master ORDER BY type,name").fetchall()
            keys = {t: [c[1] for c in declaration if c[5]] for t, declaration in db.schema.items()}

            def raw_rows(t):
                order = " ORDER BY " + ",".join(map(quote, keys[t])) if keys[t] else ""
                return conn.execute("SELECT * FROM " + quote(t) + order).fetchall()

            before = {t: raw_rows(t) for t in db.schema}
            kinds = {t: {c[1]: c[2] for c in db.schema[t]} for t in (
                "Armor", "MonsterType", "Rule", "Weapon", "MonsterTalent", "Effect", "MonsterGroupMember", "MatrixIC")}

            def normalize(t, rows):
                columns = list(kinds[t])
                result = {}
                for row in rows:
                    values = {}
                    for column, value in zip(columns, row):
                        if value is None:
                            value = ""
                        elif "INT" in kinds[t][column].upper() and isinstance(value, (int, float)):
                            value = int(integer_text(value, t + "." + column))
                        values[column] = value
                    result[values[keys[t][0]]] = values
                return result

            original = {t: normalize(t, before[t]) for t in kinds}
            target = {t: {i: dict(r) for i, r in rows.items()} for t, rows in original.items()}
            armor_donors = {r[0]: dict(zip(kinds["Armor"], r)) for r in before["Armor"]}
            exact_armor = dict(armor_donors)
            for table in ("Armor", "MonsterGroupMember"):
                require(not any(FIRST_ARMOR_ID <= i <= LAST_ENEMY_ID for i in original[table]),
                        f"Official {table} uses the reserved EnemyVariety ID range")
            authored, expected_names = set(), {}
            inputs = [("Armor", "ArmorModel.csv"), ("MonsterType", "MonsterTypeModel.csv")]
            for t, filename in inputs:
                paths = [p for p in (config_dir / filename, config_dir / (filename + ".disabled")) if p.is_file()]
                require(len(paths) == 1, "Ambiguous source: " + filename)
                with paths[0].open(encoding="utf-8-sig", newline="") as handle:
                    rows = list(csv.DictReader(handle))
                converted, seen = [], set()
                for raw in rows:
                    if not raw.get(keys[t][0], "").strip():
                        continue
                    identity = int(raw[keys[t][0]])
                    require(identity not in seen, f"Duplicate authored row: {t} {identity}")
                    seen.add(identity)
                    changes = {}
                    for c, value in raw.items():
                        if c.startswith("_") or c == keys[t][0] or not value or not value.strip():
                            continue
                        if t == "MonsterType" and c != "ArmorTypeId":
                            continue
                        require(c in kinds[t], "Unknown authored column: " + c)
                        if "INT" in kinds[t][c].upper():
                            changes[c] = int(Decimal(value).to_integral_value(rounding=ROUND_HALF_EVEN))
                        elif kinds[t][c].upper() == "REAL":
                            changes[c] = float(value)
                        else:
                            changes[c] = value
                    source = raw.get("_clone", "").strip()
                    require(t in ("Armor", "MonsterGroupMember") or not source, "MonsterType clone outside armor scope")
                    if t == "Armor" and not source and identity in original[t]:
                        require(not changes, f"Unexpected shipped armor overrides: {identity}")
                        continue
                    converted.append((identity, source, changes, raw.get("_comment", "")))
                    if t == "MonsterType":
                        authored.add(identity)
                for identity, source, changes, comment in converted:
                    if t == "MonsterType":
                        require(identity in target[t], f"Authored row missing: {t} {identity}")
                        target[t][identity].update(changes)
                        continue
                    require(FIRST_ARMOR_ID <= identity < FIRST_ROSTER_ID, f"Unreserved armor ID: {identity}")
                    require(source and int(source) in original[t], f"Authored clone source missing: {t} {source}")
                    target[t][identity] = {**original[t][int(source)], **changes, keys[t][0]: identity}
                    exact_armor[identity] = {**armor_donors[int(source)], **changes, keys[t][0]: identity}
                    family = comment.split(" tier PL ")[0].replace("-", " ").title()
                    label = db.locale.get("ArmorName." + source, family)
                    label = re.sub(r'\s*(?:\(PL\s*[1-9]\d*\)|(?:PL|Lvl)\s*[1-9]\d*)\s*$', '', label, flags=re.I)
                    expected_names["ArmorName." + str(identity)] = f"{label} (PL {target[t][identity]['PowerLevel']})"
                counts["authored_rows"] += len(converted)

            with closing(sqlite3.connect(":memory:")) as roster_db:
                db.connection.backup(roster_db)
                roster_db.executescript(roster_bytes.decode("utf-8-sig"))
                members = normalize("MonsterGroupMember", roster_db.execute('SELECT * FROM "MonsterGroupMember"').fetchall())
            new_members = members.keys() - original["MonsterGroupMember"].keys()
            require(len(new_members) <= LAST_ENEMY_ID - FIRST_ROSTER_ID + 1, "EnemyVariety roster exceeds its reserved ID range")
            target["MonsterGroupMember"] = {
                identity: row for identity, row in members.items() if identity not in new_members}
            for index, old_id in enumerate(sorted(new_members)):
                identity = FIRST_ROSTER_ID + index
                target["MonsterGroupMember"][identity] = {**members[old_id], "MonsterGroupMemberId": identity}
            counts["reserved_roster_ids"] = len(new_members)
            counts.update({"independent_roster_" + name: value for name, value in roster_check["checks"].items()})
            require(target["Rule"][82]["ConfigName"] == "Max Enemy Power Level", "Rule82 declaration changed")
            rules = fixes.get("rules", {})
            require(isinstance(rules, dict) and not set(rules) - {"82"}, "Unsupported enemy rules")
            fields = rules.get("82", {"Value": target["Rule"][82]["Value"]})
            require(isinstance(fields, dict) and set(fields) == {"Value"}, "Unsupported enemy rule fields")
            ceiling = fields["Value"]
            require(type(ceiling) is int and -(2 ** 63) <= ceiling < 2 ** 63, "Invalid enemy rule integer")
            target["Rule"][82]["Value"] = ceiling
            groups, ambiguous = defaultdict(dict), set()
            for row in original["MonsterType"].values():
                pg, pl = row["PowerGroupId"], row["PowerLevel"]
                if pl in groups[pg]:
                    ambiguous.add(pg)
                groups[pg][pl] = row
            for pg, levels in groups.items():
                if set(levels) != set(range(1, 21)) or any(r["MonsterTypeId"] in authored for r in levels.values()):
                    continue
                require(pg not in ambiguous, f"Ambiguous full armor ladder: {pg}")
                signature = tuple(levels[p]["ArmorTypeId"] for p in range(1, 11))
                donors = [g for identity, g in groups.items() if identity not in ambiguous and set(g) == set(range(1, 21))
                          and all(r["MonsterTypeId"] in authored for r in g.values())
                          and tuple(g[p]["ArmorTypeId"] for p in range(1, 11)) == signature]
                ladders = {tuple(target["MonsterType"][g[p]["MonsterTypeId"]]["ArmorTypeId"] for p in range(1, 21)) for g in donors}
                require(len(ladders) == 1, f"New armor family ambiguous: PG {pg}")
                for p, pointer in zip(range(1, 21), next(iter(ladders))):
                    target["MonsterType"][levels[p]["MonsterTypeId"]]["ArmorTypeId"] = pointer
                    counts["new_ladder_armor_assignments"] += 1

            # Independent interpretation of the reviewed sparse document.
            update_columns = {
                "MonsterType": {"HitPoints", "MovePoints", "MaxTalentCount", "WeaponTypeId", "EffectId"},
                "Weapon": {"Accuracy1", "Accuracy2"},
                "MonsterTalent": {"TargetEffect", "MonsterTalentGroup"},
                "Effect": {"IconAsset"},
                "MatrixIC": {"ActionType1", "ActionPower1", "ActionType2", "ActionPower2", "SecurityTally"},
            }
            permitted_columns, inserted_tables, seen_updates = defaultdict(set), {"Armor", "MonsterGroupMember"}, set()

            def check_values(spec):
                for column, value in spec['set'].items():
                    if (spec["table"], column) == ("Effect", "IconAsset"):
                        require(isinstance(value, str) and value and conn.execute(
                            "SELECT 1 FROM Talent WHERE IconPng=?", (value,)).fetchone(), "Unknown talent icon")
                        continue
                    require(type(value) in (int, float) and math.isfinite(value), 'Non-numeric surgical value')
                    require(float(value).is_integer(), 'Fractional surgical integer value')

            for spec in fixes.get("updates", []):
                check_values(spec)
                table, identity = spec["table"], spec["id"]
                require(table in update_columns and identity in original[table], "Unsupported surgical target")
                require(set(spec["set"]) <= update_columns[table] and set(spec["set"]) == set(spec["expect"]),
                        "Unsupported surgical fields")
                for field, value in spec["expect"].items():
                    require((table, identity, field) not in seen_updates, "Duplicate surgical assignment")
                    seen_updates.add((table, identity, field))
                    require(original[table][identity][field] == value, f"Native surgical target changed: {table} {identity}.{field}")
                target[table][identity].update(spec["set"])
                permitted_columns[table].update(spec["set"])
                counts["surgical_update_cells"] += len(spec["set"])
            for spec in fixes.get("updates", []):
                for field, pointer in spec["set"].items():
                    referenced = {("MonsterType", "WeaponTypeId"): "Weapon", ("MonsterType", "EffectId"): "Effect",
                                  ("MonsterTalent", "TargetEffect"): "Effect"}.get((spec["table"], field))
                    require(not referenced or pointer in target[referenced], "Unresolved surgical pointer")

            native_effects = {row[0]: dict(zip(kinds["Effect"], row)) for row in before["Effect"]}
            for table, identity, field in seen_updates:
                if table == "Effect":
                    require(any(r["TargetEffect"] == identity for r in target["MonsterTalent"].values())
                            and not any(r["EffectId"] == identity for r in target["MonsterType"].values())
                            and not conn.execute("SELECT 1 FROM Talent WHERE ? IN (SelfEffect,TargetEffect)",
                                                 (identity,)).fetchone(), f"Not an enemy talent effect: {identity}")
                    # Keep all other fields byte-for-byte equivalent to SQLite's raw values.
                    native_effects[identity][field] = target[table][identity][field]
            native_monsters = {row[0]: dict(zip(kinds["MonsterType"], row)) for row in before["MonsterType"]}
            for ident, row in native_monsters.items():
                row["EffectId"] = target["MonsterType"][ident]["EffectId"]
            scaling, effects, effect_names = scaling_verifier.expected_combat(
                native_monsters.values(), native_effects, kinds["Effect"], db.locale, policy)
            for ident, change in scaling.items():
                target["MonsterType"][ident].update(change)
            target["Effect"].update(normalize("Effect", (tuple(r.values()) for r in effects.values())))
            counts["high_pl_stat_rows"] = len(scaling)
            counts["reserved_evasion_effect_ids"] = len(effects)
            inserted_tables.add("Effect")
            permitted_columns["MonsterType"].update(("InitBonus", "CritRate", "EffectId"))

            denied = []

            def authorizer(action, table, column, _db, _trigger):
                if action == sqlite3.SQLITE_UPDATE:
                    allowed = ((table == "MonsterType" and column == "ArmorTypeId")
                               or (table == "Rule" and column == "Value")
                               or (table == "MonsterGroupMember" and column != "MonsterGroupMemberId")
                               or column in permitted_columns.get(table, set()))
                elif action == sqlite3.SQLITE_INSERT:
                    allowed = table in inserted_tables
                elif action == sqlite3.SQLITE_DELETE:
                    allowed = table == "MonsterGroupMember"
                elif action in (sqlite3.SQLITE_CREATE_TABLE,
                                sqlite3.SQLITE_DROP_TABLE, sqlite3.SQLITE_ALTER_TABLE,
                                sqlite3.SQLITE_CREATE_TRIGGER, sqlite3.SQLITE_DROP_TRIGGER,
                                sqlite3.SQLITE_CREATE_INDEX, sqlite3.SQLITE_DROP_INDEX,
                                sqlite3.SQLITE_CREATE_VIEW, sqlite3.SQLITE_DROP_VIEW):
                    allowed = False
                else:
                    return sqlite3.SQLITE_OK
                if not allowed:
                    denied.append(f"{table}.{column}" if column else table)
                return sqlite3.SQLITE_OK if allowed else sqlite3.SQLITE_DENY

            def apply():
                conn.set_authorizer(authorizer)
                try:
                    conn.executescript(sql_bytes.decode("utf-8-sig"))
                except sqlite3.DatabaseError as exc:
                    if denied:
                        raise AssertionError("Forbidden SQL write: " + denied[0]) from exc
                    raise
                finally:
                    conn.set_authorizer(None)

            apply()
            require(conn.execute("SELECT type,name,tbl_name,sql FROM sqlite_master ORDER BY type,name").fetchall() == schema,
                    "SQL schema changed")
            actual = {t: normalize(t, raw_rows(t)) for t in kinds}
            for t, rows in target.items():
                require(set(actual[t]) == set(rows), "Row identities differ: " + t)
                for identity, expected_row in rows.items():
                    differences = {c: (value, actual[t][identity][c]) for c, value in expected_row.items()
                                   if value != actual[t][identity][c]}
                    require(not differences, f"Row mismatch: {t} {identity}: {differences}")
                    counts["exact_owned_rows"] += 1
            for row in raw_rows("Armor"):
                require(tuple(exact_armor[row[0]].values()) == row, f"Raw armor row mismatch: {row[0]}")
            exact_effects = native_effects | effects
            for row in raw_rows("Effect"):
                require(tuple(exact_effects[row[0]].values()) == row, f"Raw effect row mismatch: {row[0]}")
            for t in db.schema:
                if t not in kinds:
                    require(raw_rows(t) == before[t], "Unowned table changed: " + t)
                    counts["unchanged_tables"] += 1
            card_text = security_card_descriptions(db.locale)
            require(locale == expected_names | effect_names | card_text,
                    "Locale entries do not match authored armor, enemy effects and Security AI text")
            for identity, row in actual["MonsterType"].items():
                require(row["ArmorTypeId"] in (0, -1, None, "") or row["ArmorTypeId"] in actual["Armor"],
                        f"Unresolved effective armor: MonsterType {identity} ArmorTypeId={row['ArmorTypeId']}")
                counts["effective_armor_references"] += 1
                if row["ArmorTypeId"] != original["MonsterType"][identity]["ArmorTypeId"]:
                    require(row["ArmorTypeId"] in actual["Armor"], f"Unresolved authored armor: {identity}")
                    counts["authored_armor_references"] += 1
            # Armor resolution always runs. Keep the broader native weapon and
            # talent/effect integrity checks available under their existing names.
            native_checks = {
                "native_high_PL_gear_resolution": "NOT RUN: opt in with --native-integrity; all effective armor resolution ran",
                "native_talent_effect_resolution": "NOT RUN: opt in with --native-integrity; native talent rows were compared unchanged",
            }
            if native_integrity:
                weapon_ids = {r[0] for r in conn.execute("SELECT WeaponId FROM Weapon")}
                effect_ids = {r[0] for r in conn.execute("SELECT EffectId FROM Effect")}
                for row in actual["MonsterType"].values():
                    if row["PowerLevel"] >= 11:
                        require(row["WeaponTypeId"] in weapon_ids,
                                f"Unresolved high-PL WeaponTypeId: {row['MonsterTypeId']}")
                        require(row["ArmorTypeId"] in actual["Armor"],
                                f"Unresolved high-PL ArmorTypeId: {row['MonsterTypeId']}")
                for identity, effect in conn.execute("SELECT MonsterTalentId,TargetEffect FROM MonsterTalent"):
                    require(not effect or effect in effect_ids, f"Unresolved talent effect: {identity}")
                native_checks = {name: "PASS" for name in native_checks}
            # Preserve the independent per-PL weighted-pool check alongside
            # the full row comparison when roster authoring is enabled.
            roster_groups = {r["MonsterGroupId"] for identity, r in actual["MonsterGroupMember"].items()
                             if identity not in original["MonsterGroupMember"]}
            for group in roster_groups:
                for pl in range(1, 21):
                    def pool(rows):
                        values = Counter()
                        for row in rows.values():
                            if row["MonsterGroupId"] == group and row["MinPowerLevel"] <= pl and (not row["MaxPowerLevel"] or pl < row["MaxPowerLevel"]):
                                key = tuple(row[c] for c in ("MonsterType", "Slot", "Faction", "MinSecLevel", "MaxSecLevel", "Exclusive"))
                                values[key] += row["WeightedRoll"]
                        return values
                    require(pool(actual["MonsterGroupMember"]) == pool(target["MonsterGroupMember"]),
                            f"Roster weight mismatch: {group} PL {pl}")
                    counts["roster_PL_checks"] += 1
            first = {t: raw_rows(t) for t in db.schema}
            apply()
            for t in db.schema:
                require(raw_rows(t) == first[t], "Repeated SQL application accumulates changes: " + t)
            counts["repeat_application_tables"] = len(db.schema)
            counts["localized_inserted_armors"] = len(set(target["Armor"]) - set(original["Armor"]))
            counts["localized_authored_armors"] = len(expected_names)
            counts["localized_security_cards"] = len(card_text)
            db.assert_unchanged()
            require(roster_path.read_bytes() == roster_bytes, "Roster input moved during verification")
            require(policy_path.read_bytes() == policy_bytes, "Scaling policy moved during verification")
        return {"status": "PASS", "scope": "Enemy armor, PL1-20 rosters, high-PL combat scaling, authored Rule82 and surgical corrections",
                "sql_sha256": hashlib.sha256(sql_bytes).hexdigest(), "checks": dict(counts),
                "native_integrity_checks": native_checks,
                "legacy_roster_checks": roster_check["legacy_checks"],
                "native_runtime": "NOT RUN: merged armor, roster and surgical-fix payload remains to be tested in a newly generated mission"}
    finally:
        conn.close()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--sql", type=Path, default=PROJECT / "prepared/_data/data.sql")
    p.add_argument("--data", type=Path, default=DEFAULT_DB)
    p.add_argument("--config-dir", type=Path, default=CONFIG)
    p.add_argument("--report", type=Path)
    p.add_argument("--native-integrity", action="store_true",
                   help="also run global native gear/effect resolution checks")
    args = p.parse_args()
    result = verify(args.sql, args.data, args.config_dir, args.native_integrity)
    if args.report:
        from export_enemy_difficulty import guarded_write, encode
        guarded_write(args.report, encode(result))
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
