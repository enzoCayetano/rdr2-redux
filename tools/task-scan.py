"""Step 1 of the sync framework plan: record which game tasks each ped runs.

Polls the in-game dev bridge, samples the player and nearby peds, and writes one
JSON line per change so the catalog can be built from a real session.

The dev bridge must be on: a file `scripts\\RDR2Coop.devbridge` in the game folder,
or `[Testing] DevBridge=Yes` in RDR2Coop.ini.

  python tools/task-scan.py --seconds 600
  python tools/task-scan.py --label punch --seconds 90

Output: .ingame/task-scan-<time>.jsonl, one record per (ped, active-set change):
  {"t": 1234, "label": "punch", "ped": 42, "kind": "player|npc", "active": [11, 23]}
"""

import argparse
import json
import time
import urllib.error
import urllib.request
from datetime import datetime
from pathlib import Path

BRIDGE = "http://127.0.0.1:{port}"
HEADERS = {"X-RDR2Coop-Dev": "1"}


def get(port: int, path: str) -> dict | None:
    try:
        req = urllib.request.Request(BRIDGE.format(port=port) + path, headers=HEADERS)
        with urllib.request.urlopen(req, timeout=2) as r:
            return json.loads(r.read())
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError):
        return None


def tasks(port: int, ped: int) -> list[int] | None:
    j = get(port, f"/tasks?ped={ped}&from=0&to=740")
    if not j or not j.get("ok"):
        return None
    return list(j.get("active", []))


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=27469)
    ap.add_argument("--seconds", type=float, default=600)
    ap.add_argument("--label", default="")
    ap.add_argument("--npc-limit", type=int, default=6)
    ap.add_argument("--out", type=Path, default=None)
    args = ap.parse_args()

    if get(args.port, "/ping") is None:
        print("dev bridge not answering; start the game with the bridge on")
        return 1

    out = args.out or Path(".ingame") / f"task-scan-{datetime.now():%Y%m%d-%H%M%S}.jsonl"
    out.parent.mkdir(parents=True, exist_ok=True)
    print(f"writing {out}")

    last: dict[int, tuple] = {}
    end = time.time() + args.seconds
    with out.open("w", encoding="utf-8") as f:
        while time.time() < end:
            peds: list[tuple[int, str]] = []
            st = get(args.port, "/state")
            if st:
                me = (st.get("player") or {}).get("handle")
                if me:
                    peds.append((int(me), "player"))
            near = get(args.port, "/nearby?radius=40&limit=30")
            for p in (near or {}).get("entities", []):
                if p.get("kind") in ("ped", "animal") and len(peds) <= args.npc_limit:
                    peds.append((int(p["handle"]), "npc"))

            for ped, kind in dict(peds).items():
                active = tasks(args.port, ped)
                if active is None:
                    continue
                key = tuple(active)
                if last.get(ped) == key:
                    continue
                last[ped] = key
                rec = {"t": round(time.time() * 1000), "label": args.label, "ped": ped, "kind": kind, "active": active}
                f.write(json.dumps(rec) + "\n")
                f.flush()
                if kind == "player":
                    print(f"  player: {active}")
            time.sleep(0.4)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
