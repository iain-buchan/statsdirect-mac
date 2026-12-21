"""Offline agy subprocess used by Gemini tests. All state and capture files belong to this test run."""
import json
import os
from pathlib import Path
import sys
import time

profile = Path(sys.argv[1])
args = sys.argv[2:]
home = Path(os.environ["HOME"])
workspace = Path.cwd()


def append(name, value):
    with (profile / name).open("a", encoding="utf-8") as output:
        output.write(json.dumps(value, ensure_ascii=False) + "\n")


def read(name, default=""):
    file = profile / name
    return file.read_text(encoding="utf-8") if file.is_file() else default


def mode():
    return read("mode.txt").strip()


def emit(value):
    print(json.dumps(dict(jsonrpc="2.0", **value)), flush=True)


def update(kind, **extra):
    emit(dict(method="session/update", params=dict(sessionId=session, update=dict(sessionUpdate=kind, **extra))))


append("calls.jsonl", args)
settings = json.loads((home / ".gemini/antigravity-cli/settings.json").read_text())
assert settings["toolPermission"] == "strict" and not settings["useG1Credits"] and not settings["agentMode"]
assert not any(os.environ.get(x) for x in ("GOOGLE_API_KEY", "GEMINI_API_KEY", "AGY_ADC_AUTH", "GOOGLE_APPLICATION_CREDENTIALS",
                                          "STATSDIRECT_GEMINI_SENTINEL"))
assert all(key + "(*)" in settings["permissions"]["deny"]
           for key in ["command", "read_file", "write_file", "mcp", "read_url", "execute_url", "download_url"])
assert not list(workspace.iterdir()) and workspace.stat().st_mode & 0o077 == 0
assert home.parent.stat().st_mode & 0o077 == 0
if args == ["login"]:
    if mode() == "login-idle":
        time.sleep(60)
    (profile / "account.txt").write_text(read("next-account.txt", "learner@example.test"), encoding="utf-8")
    sys.exit(0)
if args == ["login", "--status"]:
    email = read("account.txt").strip()
    if mode() == "status-idle":
        time.sleep(60)
    if not email:
        sys.exit(1)
    print("Signed in as " + email if mode() != "no-email" else "Signed in")
    sys.exit(0)
assert args[0] == "acp" and "--disable-telemetry" in args and "--sandbox" in args
if mode() == "startup-idle":
    time.sleep(60)
stopped = None
session = None
number = 0
current = "gemini-helium"


def config():
    return [dict(id="model", category="model", type="select", currentValue=current,
                 options=[dict(value="gemini-helium", name="Gemini Helium"),
                          dict(value="gemini-hydrogen", name="Gemini Hydrogen"),
                          dict(value="paid-other", name="Third-party model")])]


for line in sys.stdin:
    p = json.loads(line)
    method = p.get("method")
    append("rpc.jsonl", method)
    if not method:
        continue
    params = p["params"]
    if method == "initialize":
        assert not params["clientCapabilities"]
        result = dict(protocolVersion=1, agentCapabilities={})
    elif method == "session/new":
        if mode() == "reorder" and session is not None:
            update("config_option_update", configOptions=[{"id": "model", "currentValue": "paid-other"}])
        assert params["mcpServers"] == [] and not list(Path(params["cwd"]).iterdir())
        number += 1
        if mode() != "reused":
            session = "session-" + str(number)
        current = "gemini-helium"
        if mode() == "signed-out":
            emit(dict(id=p["id"], error=dict(code=-32000, message="PRIVATE_ERROR")))
            continue
        if mode() == "external":
            (profile / "account.txt").write_text("changed@example.test")
        result = dict(sessionId=session, configOptions=config() if mode() != "no-model" else [])
        if mode() == "reorder":
            result["configOptions"][0]["options"].reverse()
        if mode() == "ambiguous":
            result["configOptions"][0]["options"].append(dict(value="gemini-helium", name="Other model"))
    elif method == "session/set_config_option":
        assert params["sessionId"] == session and params["configId"] == "model"
        assert params["value"] in ("gemini-hydrogen", "gemini-helium")
        if mode() != "refuse-model":
            current = params["value"]
        result = dict(configOptions=config())
    elif method == "session/cancel":
        if mode() == "partial" and stopped is not None:
            emit(dict(id=stopped, result={"stopReason": "cancelled"}))
            stopped = None
        continue
    elif method == "session/prompt":
        assert params["sessionId"] == session
        append("prompts.jsonl", params["prompt"][0]["text"])
        append("models.jsonl", current)
        which = mode()
        if which == "tool":
            emit(dict(method="session/request_permission", id=80, params=dict(sessionId=session, options=[])))
            continue
        if which == "filesystem":
            emit(dict(method="fs/read_text_file", id=90, params=dict(sessionId=session, path="NEVER_READ")))
            continue
        if which == "tool-update":
            update("tool_call", title="NEVER_RUN")
        if which == "interrupted":
            print("PRIVATE_ERROR", file=sys.stderr)
            sys.exit(1)
        if which == "malformed":
            print("PRIVATE_ERROR", flush=True)
            continue
        if which == "wrong-session":
            session = "wrong"
        if which == "partial":
            stopped = p["id"]
            update("agent_message_chunk", content=dict(type="text", text="first"))
            continue
        if which in ("idle", "status-change"):
            if which != "idle":
                update("agent_message_chunk", content=dict(type="text", text="first"))
            if which == "status-change":
                (profile / "account.txt").write_text("changed@example.test")
            else:
                while True:
                    update("agent_thought_chunk", content=dict(type="text", text="PRIVATE_THOUGHT"))
                    time.sleep(0.1)
        update("agent_thought_chunk", content=dict(type="text", text="PRIVATE_THOUGHT"))
        answer = read("reply.txt", "Synthetic Gemini reply.")
        update("config_option_update", configOptions=config())
        n = max(1, len(answer) // 2)
        for chunk in (answer[:n], answer[n:]):
            if chunk:
                update("agent_message_chunk", content=dict(type="text", text=chunk))
        result = dict(stopReason="max_tokens" if which == "short" else "end_turn")
    else:
        raise ValueError(method)
    emit(dict(id=p["id"], result=result))
    if method == "session/new" and mode() == "stall-writing":
        time.sleep(60)
