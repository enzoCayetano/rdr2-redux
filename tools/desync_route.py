"""One route through the desync score (next-steps plan S5, section 6), against the running game.

    python tools/desync_route.py             # the full route, about 4 minutes
    python tools/desync_route.py --fast      # 10 s steps instead of 60, a smoke run
    python tools/desync_route.py --record    # write this run's peak total as tools/desync-baseline.json

The route: ride with a partner for 60 s, split 300 m apart for 60 s, rejoin, a 60 s gunfight in
Valentine, a 60 s train ride. /watchdog is read every 5 s and its "desync" object recorded; the run
exits 1 when the peak total is over 30 or more than 20% above tools/desync-baseline.json (a null
baseline is not compared: there is nothing to compare with yet).

Needs RDR2 in Story Mode with the mod hosting ([Coop] RunServer=Yes) and the dev bridge on
(python tools/rdr2_mcp.py on). The partner is tools/bin/Release/FakePlayer.dll through bots_live.Bot;
without it the partner steps say so and still run their time.

Summary: .ingame/<time>-desync/route.json (and the bot's own log beside it).
"""
import argparse
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rdr2_mcp as b  # noqa: E402

BASELINE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "desync-baseline.json")
SAMPLE_S = 5
FAIL_TOTAL = 30
BASELINE_SLACK = 1.2
VALENTINE = (-283, 790, 118)   # the main street: x, y, ground height


def log(msg):
    print(time.strftime("%H:%M:%S"), msg, flush=True)


def call(method, path, params=None):
    r = b.call(method, path, params)
    if not r.get("ok"):
        raise SystemExit(f"{method} {path} failed: {r.get('error') or r}")
    return r


def try_call(method, path, params=None):
    """An optional action: a refusal (no horse in reach, a spawn cap) is logged, not fatal."""
    r = b.call(method, path, params)
    if not r.get("ok"):
        log(f"  {method} {path} refused: {r.get('error') or r}")
    return r


def player_pos():
    me = call("GET", "/state").get("player")
    if not me:
        raise SystemExit("/state has no player (loading screen?)")
    p = me["pos"]
    return p["x"], p["y"]


class Run:
    def __init__(self, fast):
        self.fast = fast
        self.samples = []
        self.t0 = time.time()
        self.step = "start"

    def seconds(self, want):
        return 10 if self.fast else want

    def sample(self):
        wd = call("GET", "/watchdog")
        d = wd.get("desync")
        if not isinstance(d, dict):
            raise SystemExit("/watchdog has no desync object: the installed mod is older than this script")
        d["step"] = self.step
        d["atS"] = round(time.time() - self.t0, 1)
        self.samples.append(d)
        log(f"  desync {d.get('total')} (stand-in {d.get('standIn')}, copies {d.get('copies')}, "
            f"npcs {d.get('npcs')}, hits {d.get('hits')})")

    def hold(self, want):
        end = time.time() + self.seconds(want)
        while time.time() < end:
            time.sleep(max(0.1, min(SAMPLE_S, end - time.time())))
            self.sample()

    def start_step(self, name):
        self.step = name
        log(f"step: {name}")


def start_bot(out):
    try:
        from bots_live import Bot
        bot = Bot("DesyncRoute", log_dir=out)
        if not bot.wait_for("joined", 30):
            bot.quit()
            log("no bot joined: the partner steps run alone")
            return None
        log("bot joined")
        return bot
    except Exception as e:  # noqa: BLE001 - a missing bot build is a skipped partner, not a failed run
        log(f"no bot ({e}): the partner steps run alone")
        return None


def route(run, bot):
    run.start_step("ride together")
    if bot:
        bot.send({"cmd": "follow", "dist": 4})
    else:
        log("step skipped: no bot")
    try_call("POST", "/act/interact", {"action": "mount", "instant": "1"})
    x, y = player_pos()
    try_call("POST", "/act/move", {"x": x, "y": y + 120, "speed": 2})
    run.hold(60)

    run.start_step("split 300 m apart")
    if bot:
        x, y = player_pos()
        bot.send({"cmd": "move", "x": x + 300, "y": y})
    else:
        log("step skipped: no bot")
    run.hold(60)

    run.start_step("rejoin")
    if bot:
        bot.send({"cmd": "follow", "dist": 4})
    else:
        log("step skipped: no bot")
    run.hold(30)

    run.start_step("gunfight in Valentine")
    x, y, z = VALENTINE
    try_call("POST", "/cmd", {"line": f"tp {x} {y} {z}"})
    time.sleep(4)   # the ground there streams in
    try_call("POST", "/world/clear")
    try_call("POST", "/world/env", {"godmode": "1"})
    end = time.time() + run.seconds(60)
    while time.time() < end:
        try_call("POST", "/world/spawn", {"kind": "lawman", "count": 3, "dist": 20})
        try_call("POST", "/act/combat", {"action": "hostiles", "ms": 8000})
        run.hold(max(0, min(20, end - time.time())))
    try_call("POST", "/world/env", {"godmode": "0"})
    try_call("POST", "/world/clear")

    run.start_step("train ride")
    log("TODO: step skipped: no endpoint - the bridge spawns a wagon, coach or cart but no train, "
        "and nothing boards one; the wait still runs so the samples are comparable")
    run.hold(60)


def load_baseline():
    if not os.path.exists(BASELINE):
        return {"total": None}
    with open(BASELINE, encoding="utf-8") as f:
        return json.load(f)


def main():
    ap = argparse.ArgumentParser(description="Ride the desync route (plan S5, section 6) and score it.")
    ap.add_argument("--record", action="store_true", help="write this run's peak total as the baseline")
    ap.add_argument("--fast", action="store_true", help="10 s steps instead of 60, for a smoke run")
    a = ap.parse_args()

    ping = b.call("GET", "/ping", timeout=5)
    if not ping.get("ok"):
        print(f"the dev bridge isn't answering: {ping.get('error')}\n"
              "  turn it on with python tools/rdr2_mcp.py on; the game in Story Mode, the mod hosting",
              file=sys.stderr)
        return 2

    out = os.path.join(b.REPO, ".ingame", time.strftime("%Y%m%d-%H%M%S") + "-desync")
    os.makedirs(out, exist_ok=True)
    log(f"game {ping.get('version')}, bridge on {b.PORT}"
        + (", fast run" if a.fast else "") + f", artifacts in {out}")

    baseline = load_baseline()
    bot = start_bot(out)
    run = Run(a.fast)
    try:
        run.sample()
        route(run, bot)
    finally:
        if bot:
            bot.quit()

    totals = [float(s.get("total") or 0) for s in run.samples]
    if len(totals) < 2:
        print('too few /watchdog samples; nothing recorded or compared')
        return 1
    peak = max(totals) if totals else 0
    mean = round(sum(totals) / len(totals), 1) if totals else 0
    steps = {}
    for s in run.samples:
        steps.setdefault(s["step"], []).append(float(s.get("total") or 0))
    summary = {"version": ping.get("version"), "fast": a.fast, "samples": len(totals), "peakTotal": peak,
               "meanTotal": mean, "baseline": baseline.get("total"),
               "stepPeaks": {k: max(v) for k, v in steps.items()}, "route": run.samples}
    path = os.path.join(out, "route.json")
    with open(path, "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=1)

    if a.record:
        with open(BASELINE, "w", encoding="utf-8") as f:
            json.dump({"total": peak}, f, indent=1)
        log(f"baseline recorded: {peak} in {BASELINE}")

    base = baseline.get("total")
    over = peak > FAIL_TOTAL
    worse = base is not None and peak > float(base) * BASELINE_SLACK
    log(f"desync: peak {peak:g}, mean {mean:g} over {len(totals)} samples, "
        f"baseline {base if base is not None else 'none yet'}")
    log(f"summary: {path}")
    if over:
        log(f"FAIL: peak {peak:g} is over {FAIL_TOTAL}")
    if worse:
        log(f"FAIL: peak {peak:g} is more than {int((BASELINE_SLACK - 1) * 100)}% above the baseline {base}")
    return 1 if over or worse else 0


if __name__ == "__main__":
    sys.exit(main())
