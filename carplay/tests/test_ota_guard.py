#!/usr/bin/env python3
import os, pathlib, signal, stat, subprocess, sys, tempfile, time

BIN = sys.argv[1]
assert os.path.exists(BIN), BIN

FAKE_IPTABLES = r'''#!/bin/sh
state="$FAKE_STATE/$(basename "$0")"
mkdir -p "$state"
printf '%s\n' "$*" >> "$FAKE_LOG/iptables.log"
chain=ALLPLAY_OTA_BLOCK
case "$1" in
  -S)
    [ -f "$state/chain" ] || exit 1
    echo "-N $chain"
    cat "$state/rules" 2>/dev/null
    exit 0 ;;
  -N)
    [ -f "$state/chain" ] && exit 1
    touch "$state/chain"; : > "$state/rules"; exit 0 ;;
  -C)
    [ "$2" = "OUTPUT" ] && [ "$3" = "-j" ] && [ "$4" = "$chain" ] || exit 1
    [ -f "$state/jump" ]; exit $? ;;
  -I) touch "$state/jump"; exit 0 ;;
  -D)
    [ -f "$state/jump" ] || exit 1
    rm -f "$state/jump"; exit 0 ;;
  -F) : > "$state/rules"; exit 0 ;;
  -X) rm -f "$state/chain" "$state/rules" "$state/jump"; exit 0 ;;
  -A) shift; printf '%s\n' "-A $chain $*" >> "$state/rules"; exit 0 ;;
esac
exit 0
'''

FAKE_NSLOOKUP = r'''#!/bin/sh
case "$1" in
  va.car.cn)
    echo "Server: 127.0.0.1"
    echo "Address: 127.0.0.1#53"
    echo "Name: va.car.cn.eo.dnse4.com"
    echo "Address: 203.0.113.10"
    echo "Address: 203.0.113.11"
    echo "Address: 127.0.0.53" ;;
  va.carmotors.com)
    echo "Address: 2001:db8::42" ;;
  *)
    echo "** server can't find $1: NXDOMAIN"; exit 1 ;;
esac
'''

FAKE_SV = r'''#!/bin/sh
printf '%s\n' "$*" >> "$FAKE_LOG/sv.log"
case "$1" in
  status) cat "$FAKE_STATE/sv_state" 2>/dev/null || echo "run: zen-updater: (pid 1) 10s" ;;
  stop) echo "down: zen-updater: stopped" > "$FAKE_STATE/sv_state" ;;
  start) echo "run: zen-updater: (pid 1) 0s" > "$FAKE_STATE/sv_state" ;;
esac
exit 0
'''

FAKE_SETDV = r'''#!/bin/sh
printf '%s\n' "$@" >> "$FAKE_LOG/ui.log"
exit 0
'''

FAKE_LV = r'''#!/bin/sh
echo '""'
exit 0
'''

def write_exec(path, text):
    path.write_text(text)
    path.chmod(0o755)

def set_prefs(path, text):
    path.write_text(text)
    path.chmod(0o644)

def wait_for(pred, timeout=4.0):
    end = time.time() + timeout
    while time.time() < end:
        if pred():
            return True
        time.sleep(0.05)
    return pred()

with tempfile.TemporaryDirectory(prefix="ota-guard-") as td:
    root = pathlib.Path(td)
    tools = root / "tools"; tools.mkdir()
    state = root / "state"; state.mkdir()
    fake_log = root / "log"; fake_log.mkdir()
    runtime = root / "run"; runtime.mkdir()
    spool = root / "spool"; spool.mkdir()
    (spool / "staged").mkdir()
    prefs = root / "carplay_switches"
    logfile = root / "ota-guard.log"

    write_exec(tools / "iptables", FAKE_IPTABLES)
    write_exec(tools / "ip6tables", FAKE_IPTABLES)
    write_exec(tools / "nslookup", FAKE_NSLOOKUP)
    write_exec(tools / "sv", FAKE_SV)
    write_exec(tools / "set-local-dv", FAKE_SETDV)
    write_exec(tools / "lv", FAKE_LV)

    env = os.environ.copy()
    env.update({
        "FAKE_STATE": str(state), "FAKE_LOG": str(fake_log),
        "ALLPLAY_SWITCH_PREFS_FILE": str(prefs),
        "ALLPLAY_OTA_GUARD_RUNTIME_DIR": str(runtime),
        "ALLPLAY_OTA_GUARD_LOG": str(logfile),
        "ALLPLAY_OTA_GUARD_IPTABLES": str(tools / "iptables"),
        "ALLPLAY_OTA_GUARD_IP6TABLES": str(tools / "ip6tables"),
        "ALLPLAY_OTA_GUARD_NSLOOKUP": str(tools / "nslookup"),
        "ALLPLAY_OTA_GUARD_SV": str(tools / "sv"),
        "ALLPLAY_OTA_GUARD_SPOOL": str(spool),
        "ALLPLAY_OTA_GUARD_SET_LOCAL_DV": str(tools / "set-local-dv"),
        "ALLPLAY_OTA_GUARD_LV": str(tools / "lv"),
        "ALLPLAY_OTA_GUARD_UPDATER_UID": "12345",
    })

    def run_once():
        r = subprocess.run([BIN, "--once"], env=env, timeout=15)
        assert r.returncode == 0, r

    def ipt_log():
        p = fake_log / "iptables.log"
        return p.read_text() if p.exists() else ""

    def sv_log():
        p = fake_log / "sv.log"
        return p.read_text() if p.exists() else ""

    # Off state: never touch the updater or create a firewall chain.
    set_prefs(prefs, "v1 1 1 0 0\n")
    run_once()
    assert not (state / "iptables" / "chain").exists()
    assert not (state / "iptables" / "jump").exists()
    assert sv_log() == ""

    # Turn on: iptables + ip6tables rules, updater stopped, pending data gone.
    set_prefs(prefs, "v1 1 1 1 0\n")
    for name in ("pending-command--46", "crit-data-1", "http_header_for_stream-1",
                 "handshake-response"):
        (spool / name).write_text("x")
    (spool / "staged" / "blob").write_text("x")
    (spool / "keep.txt").write_text("keep")
    (fake_log / "iptables.log").write_text("")
    (fake_log / "sv.log").write_text("")
    run_once()
    ilog = ipt_log()
    assert "-I OUTPUT 1 -j ALLPLAY_OTA_BLOCK" in ilog, ilog
    assert "down: zen-updater: stopped" in (state / "sv_state").read_text()
    for tool in ("iptables", "ip6tables"):
        rules = (state / tool / "rules").read_text()
        if tool == "iptables":
            assert rules.count("-A ALLPLAY_OTA_BLOCK ") == 2, rules
            assert "-d 203.0.113.10/32" in rules and "-d 203.0.113.11/32" in rules
            assert "127.0.0.53" not in rules
        else:
            assert rules.count("-A ALLPLAY_OTA_BLOCK ") == 1, rules
            assert "-d 2001:db8::42/128" in rules
        assert "--uid-owner 12345" in rules
        assert "--dports 80,443" in rules
        assert "--reject-with tcp-reset" in rules
    assert "pending-command--46" not in os.listdir(spool)
    assert "crit-data-1" not in os.listdir(spool)
    assert "handshake-response" not in os.listdir(spool)
    assert "blob" not in os.listdir(spool / "staged")
    assert (spool / "keep.txt").read_text() == "keep"
    assert (spool / "updater-state").read_bytes() == b"QUIESCENT"
    assert (runtime / "allplay-ota-guard.stopped").exists()
    ui = (fake_log / "ui.log").read_text()
    assert "GUI_softwareUpdateVersion" in ui and "GUI_softwareUpdateAvailable" in ui and "\nfalse\n" in ui
    assert sv_log().count("stop zen-updater") == 1

    # A second run is idempotent: no duplicated rule count or second sv stop.
    (spool / "pending-command--47").write_text("x")
    run_once()
    assert (state / "iptables" / "rules").read_text().count("-A ALLPLAY_OTA_BLOCK ") == 2
    assert sv_log().count("stop zen-updater") == 1
    assert "pending-command--47" not in os.listdir(spool)

    # Daemon: if zen-updater is respawned, it is stopped again; turning the
    # switch off removes the chain and starts the updater again.
    proc = subprocess.Popen([BIN], env=env)
    try:
        assert wait_for(lambda: (state / "iptables" / "jump").exists())
        before = sv_log().count("stop zen-updater")
        (state / "sv_state").write_text("run: zen-updater: (pid 2) 1s\n")
        assert wait_for(lambda: sv_log().count("stop zen-updater") == before + 1)
        assert (state / "sv_state").read_text().startswith("down:")
        set_prefs(prefs, "v1 1 1 0 0\n")
        assert wait_for(lambda: not (state / "iptables" / "jump").exists() and
                        not (state / "iptables" / "chain").exists() and
                        not (runtime / "allplay-ota-guard.stopped").exists())
        assert (state / "sv_state").read_text().startswith("run:")
        assert "start zen-updater" in sv_log()
        assert "ALLPLAY_OTA_BLOCK" in ipt_log()
    finally:
        proc.send_signal(signal.SIGTERM)
        rc = proc.wait(timeout=5)
        assert rc == 0, rc
    assert not (runtime / "allplay-ota-guard.pid").exists()

    # Missing prefs file after a previous on-state must fail open (switch off):
    # remove rules and restore updater instead of leaving the car blocked.
    set_prefs(prefs, "v1 1 1 1 0\n")
    run_once()
    prefs.unlink()
    (state / "sv_state").write_text("down: zen-updater: stopped\n")
    run_once()
    assert not (state / "iptables" / "chain").exists()
    assert (state / "sv_state").read_text().startswith("run:")
    assert not (runtime / "allplay-ota-guard.stopped").exists()

print("PASS ota-guard")
