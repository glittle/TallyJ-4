#!/usr/bin/env python3
"""Time and wait for a TallyJ process to serve after it starts.

A cold start used to finish SQL migrate/seed and the startup webhook before
Kestrel listened. The platform then answered API calls with an empty 500.
Cached static files could still look healthy.

Once the process is listening:

- GET /api/auth/sign-in-capabilities is 200 without waiting for SQL
- GET /api/Public/health is 503 until migrate/seed finishes, then 200
  with data.startedAt set to when this process started

--record prints that startedAt (empty when the running build does not
report one, or the site is down) and stores it in previousStartedAt for
the next pipeline step.

--wait is the step after zip deploy. It returns only when capabilities is
200 and health is 200 with a startedAt different from the recorded one, so
the process that was still serving during the upload is not treated as the
new one. The first deploy of this probe has an empty previous value; any
200 that includes startedAt counts.

--measure times the first 200 of each URL and does not require a new
startedAt. Run it immediately after a restart, including against a build
that does not report startedAt, to compare cold-start time.
"""

from __future__ import annotations

import json
import os
import sys
import time
import urllib.error
import urllib.request

CAPABILITIES_PATH = "/api/auth/sign-in-capabilities"
HEALTH_PATH = "/api/Public/health"


def started_at_from_body(body: str) -> str:
    try:
        payload = json.loads(body)
    except json.JSONDecodeError:
        return ""
    if not isinstance(payload, dict):
        return ""
    data = payload.get("data")
    if isinstance(data, dict) and data.get("startedAt"):
        return str(data["startedAt"])
    if payload.get("startedAt"):
        return str(payload["startedAt"])
    return ""


def health_is_ready(status: int, body: str, previous: str, require_new_process: bool) -> bool:
    if status != 200:
        return False
    if not require_new_process:
        return True
    started = started_at_from_body(body)
    if not started:
        return False
    if previous and started == previous:
        return False
    return True


def poll_until_ready(fetch, previous: str, timeout_s: float, poll_s: float, require_new_process: bool, sleep, monotonic):
    """fetch(path) -> (status: int, body: str). status 0 means the connection failed."""
    start = monotonic()
    deadline = start + timeout_s
    capabilities_at = None
    health_at = None
    capabilities_non_200 = 0
    last_capabilities = None
    last_health = None
    started = ""

    while True:
        cap_status, _cap_body = fetch(CAPABILITIES_PATH)
        health_status, health_body = fetch(HEALTH_PATH)
        elapsed = monotonic() - start
        last_capabilities = cap_status
        last_health = health_status

        if cap_status == 200:
            if capabilities_at is None:
                capabilities_at = elapsed
        else:
            capabilities_non_200 += 1

        if health_at is None and health_is_ready(health_status, health_body, previous, require_new_process):
            health_at = elapsed
            started = started_at_from_body(health_body)

        if capabilities_at is not None and health_at is not None:
            return {
                "ok": True,
                "capabilities_seconds": capabilities_at,
                "health_seconds": health_at,
                "capabilities_non_200": capabilities_non_200,
                "last_capabilities": last_capabilities,
                "last_health": last_health,
                "started_at": started,
            }

        if monotonic() >= deadline:
            return {
                "ok": False,
                "capabilities_seconds": capabilities_at,
                "health_seconds": health_at,
                "capabilities_non_200": capabilities_non_200,
                "last_capabilities": last_capabilities,
                "last_health": last_health,
                "started_at": started,
            }

        sleep(poll_s)


def format_result(result: dict) -> str:
    def at(seconds):
        if seconds is None:
            return "no 200 before timeout"
        return f"200 at {seconds:.1f}s"

    started = result["started_at"] or "(none)"
    return (
        f"sign-in-capabilities {at(result['capabilities_seconds'])} "
        f"({result['capabilities_non_200']} non-200 sample(s), last status {result['last_capabilities']}); "
        f"health {at(result['health_seconds'])} "
        f"(last status {result['last_health']}, startedAt {started})"
    )


def make_http_fetch(base_url: str, request_timeout: float):
    base = base_url.rstrip("/")

    def fetch(path: str):
        request = urllib.request.Request(base + path, method="GET")
        try:
            with urllib.request.urlopen(request, timeout=request_timeout) as response:
                body = response.read().decode("utf-8", errors="replace")
                return response.status, body
        except urllib.error.HTTPError as error:
            raw = error.read() if error.fp is not None else b""
            return error.code, raw.decode("utf-8", errors="replace")
        except (urllib.error.URLError, TimeoutError, OSError) as error:
            return 0, str(error)

    return fetch


def emit_variable(name: str, value: str) -> None:
    # ISO-8601 startedAt has no newline or semicolon. Azure DevOps reads this.
    print(f"##vso[task.setvariable variable={name}]{value}", flush=True)


def read_settings():
    return {
        "base_url": os.environ.get("WARMUP_BASE_URL", "https://uat.v4.tallyj.com"),
        "timeout_s": float(os.environ.get("WARMUP_TIMEOUT_SECONDS", "300")),
        "poll_s": float(os.environ.get("WARMUP_POLL_SECONDS", "5")),
        "request_timeout": float(os.environ.get("WARMUP_REQUEST_TIMEOUT_SECONDS", "60")),
        "previous": os.environ.get("WARMUP_PREVIOUS_STARTED_AT", ""),
    }


def main(argv: list[str]) -> int:
    modes = [arg for arg in argv if arg in ("--record", "--wait", "--measure")]
    if len(modes) != 1:
        print("Use one of --record, --wait, or --measure", file=sys.stderr)
        return 2

    settings = read_settings()
    fetch = make_http_fetch(settings["base_url"], settings["request_timeout"])
    mode = modes[0]

    if mode == "--record":
        status, body = fetch(HEALTH_PATH)
        started = started_at_from_body(body)
        print(f"previousStartedAt={started!r} (health status {status})", flush=True)
        emit_variable("previousStartedAt", started)
        return 0

    require_new = mode == "--wait"
    result = poll_until_ready(
        fetch,
        settings["previous"],
        settings["timeout_s"],
        settings["poll_s"],
        require_new,
        time.sleep,
        time.monotonic,
    )
    line = format_result(result)
    print(line, flush=True)
    if result["ok"]:
        return 0

    message = f"Timed out after {settings['timeout_s']:.0f}s waiting for the API. {line}"
    print(f"##vso[task.logissue type=error]{message}", flush=True)
    print(message, file=sys.stderr)
    return 1


def self_test() -> None:
    # Pairs are (capabilities response, health response) for each poll.
    steps = [
        ((500, ""), (500, "")),
        ((200, "{}"), (503, '{"success":false,"data":{"startedAt":"NEW","status":"starting"}}')),
        ((200, "{}"), (200, '{"success":true,"data":{"startedAt":"OLD","status":"healthy"}}')),
        ((200, "{}"), (200, '{"success":true,"data":{"startedAt":"NEW","status":"healthy"}}')),
    ]
    cursor = {"i": 0}

    def fetch(_path: str):
        pair = steps[min(cursor["i"], len(steps) - 1)]
        # capabilities is fetched first, health second. Advance after health.
        if fetch.which == "cap":
            fetch.which = "health"
            return pair[0]
        fetch.which = "cap"
        cursor["i"] += 1
        return pair[1]

    fetch.which = "cap"

    clock = {"now": 0.0}

    def monotonic():
        return clock["now"]

    def sleep(seconds):
        clock["now"] += seconds

    waited = poll_until_ready(fetch, previous="OLD", timeout_s=60, poll_s=5, require_new_process=True, sleep=sleep, monotonic=monotonic)
    assert waited["ok"] is True
    assert waited["capabilities_seconds"] == 5
    assert waited["health_seconds"] == 15
    assert waited["started_at"] == "NEW"
    assert waited["capabilities_non_200"] == 1
    assert "200 at 5.0s" in format_result(waited)
    assert "startedAt NEW" in format_result(waited)

    # A 200 from a build that does not report startedAt is not the new process.
    cursor["i"] = 0
    old_only = [
        ((200, "{}"), (200, '{"success":true,"data":{"status":"healthy"}}')),
    ]

    def fetch_old(_path: str):
        pair = old_only[0]
        if fetch_old.which == "cap":
            fetch_old.which = "health"
            return pair[0]
        fetch_old.which = "cap"
        return pair[1]

    fetch_old.which = "cap"
    clock["now"] = 0.0
    missed = poll_until_ready(fetch_old, previous="", timeout_s=6, poll_s=5, require_new_process=True, sleep=sleep, monotonic=monotonic)
    assert missed["ok"] is False
    assert missed["capabilities_seconds"] == 0
    assert missed["health_seconds"] is None

    # Measure mode accepts that same 200. It is how a pre-change host is timed.
    fetch_old.which = "cap"
    clock["now"] = 0.0
    measured = poll_until_ready(fetch_old, previous="", timeout_s=6, poll_s=5, require_new_process=False, sleep=sleep, monotonic=monotonic)
    assert measured["ok"] is True
    assert measured["capabilities_seconds"] == 0
    assert measured["health_seconds"] == 0
    assert started_at_from_body("") == ""
    assert started_at_from_body("not-json") == ""
    assert health_is_ready(500, "", "", True) is False
    print("wait-for-warmup self-test ok")


if __name__ == "__main__":
    if "--self-test" in sys.argv:
        self_test()
    else:
        try:
            sys.exit(main(sys.argv[1:]))
        except Exception as error:
            print(f"##vso[task.logissue type=error]{error}", flush=True)
            print(error, file=sys.stderr)
            sys.exit(1)
