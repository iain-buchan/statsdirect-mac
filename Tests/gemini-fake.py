"""Offline stand-in for Google's agy program, used by the Gemini checks. All state and capture files belong to this test run."""
import json
import os
from pathlib import Path
import sys
import time

profile = Path(sys.argv[1])
args = sys.argv[2:]
home = Path(os.environ["HOME"])
workspace = Path.cwd()
store = home / ".gemini/antigravity-cli"
token_file = store / "antigravity-oauth-token-personal"
ADDRESS = "https://accounts.google.com/o/oauth2/v2/auth?client_id=synthetic&redirect_uri=http%3A%2F%2Flocalhost%3A49152%2Fback&state=s1"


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


def update(kind, to=None, **extra):
    emit(dict(method="session/update", params=dict(sessionId=to or session, update=dict(sessionUpdate=kind, **extra))))


append("calls.jsonl", args)
settings = json.loads((store / "settings.json").read_text())
assert settings["toolPermission"] == "strict" and settings["agentMode"] == "default" and not settings["useG1Credits"]
assert not settings["allowNonWorkspaceAccess"] and settings["enableTerminalSandbox"] and settings["disableSlashCommands"]
assert all(key + "(*)" in settings["permissions"]["deny"]
           for key in ["command", "read_file", "write_file", "mcp", "read_url", "execute_url", "download_url"])
assert not any(os.environ.get(x) for x in ("GOOGLE_API_KEY", "GEMINI_API_KEY", "AGY_ADC_AUTH", "GOOGLE_APPLICATION_CREDENTIALS",
                                          "STATSDIRECT_GEMINI_SENTINEL"))
assert os.environ["AGY_CLI_DISABLE_AUTO_UPDATE"] == "true" and os.environ["AGY_CLI_FORCE_FILE_TOKEN_STORAGE"] == "true"
assert not list(workspace.iterdir()) and workspace.stat().st_mode & 0o077 == 0
assert home.parent.stat().st_mode & 0o077 == 0 and home.parent.name.startswith("StatsDirect-Gemini-")
if args == ["login"]:
    # Nothing on the path: the real program then prints the address in place of starting a browser.
    assert os.path.realpath(os.environ["PATH"]) == os.path.realpath(workspace)
    which = mode()
    if which == "login-idle":
        time.sleep(60)
    if which == "login-bad":
        for line in ["http://accounts.google.com/o/oauth2/v2/auth?redirect_uri=http%3A%2F%2Flocalhost%3A1%2F",
                     "https://accounts.google.com.example.test/o/oauth2/v2/auth?redirect_uri=http%3A%2F%2Flocalhost%3A1%2F",
                     "https://accounts.google.com/o/oauth2/v2/auth?redirect_uri=https%3A%2F%2Fexample.test%2Fback",
                     "Open " + ADDRESS + " in your browser", ADDRESS + "#fragment"]:
            print(line, flush=True)
    else:
        print("Sign in with your Google account:", flush=True)
        print(ADDRESS, flush=True)
        if which == "login-two":
            print(ADDRESS.replace("state=s1", "state=s2"), flush=True)
        # The real program waits for the browser. The stand-in waits for the driver to say that the address was opened.
        before = len(read("opened.jsonl").splitlines())
        for _ in range(250):
            if len(read("opened.jsonl").splitlines()) > before:
                break
            time.sleep(0.02)
    if which == "login-fail":
        sys.exit(3)
    token_file.write_text(read("next-token.txt", "token-1"), encoding="utf-8")
    sys.exit(0)
assert args == ["acp", "--include-default-customizations=false", "--disable-telemetry", "--sandbox"]
assert os.environ["PATH"] == "/usr/bin:/bin:/usr/sbin:/sbin"
token = token_file.read_text(encoding="utf-8") if token_file.is_file() else ""
append("tokens.jsonl", token)
if mode() == "renew":
    token_file.write_text("token-renewed", encoding="utf-8")
if mode() == "startup-idle":
    time.sleep(60)
session = None
earlier = None
number = 0
current = "helium"


def options():
    which = mode()
    listed = [dict(value="helium-low", name="Gemini Helium (Low)"), dict(value="helium", name="Gemini Helium"),
              dict(value="paid-other", name="Third-party model")]
    if which == "low-only":
        listed = [listed[0], listed[2]]
    if which == "no-model":
        listed = [listed[2]]
    return listed


def config():
    return [dict(id="model", category="model", type="select", currentValue=current, options=options())]


for line in sys.stdin:
    p = json.loads(line)
    method = p.get("method")
    append("rpc.jsonl", method)
    if not method:
        continue
    params = p["params"]
    which = mode()
    if method == "initialize":
        assert params["protocolVersion"] == 1 and not params["clientCapabilities"] and params["clientInfo"]["name"] == "StatsDirect"
        result = dict(protocolVersion=2 if which == "protocol-2" else 1, agentCapabilities={},
                      authMethods=[dict(id="api-key" if which == "no-oauth" else "oauth-personal")],
                      agentInfo=dict(name="agy", version=read("version.txt", "1.7.0").strip()))
    elif method == "session/new":
        assert params["mcpServers"] == [] and not list(Path(params["cwd"]).iterdir())
        if which == "signed-out" or (token and token in read("refused.txt").split()):
            emit(dict(id=p["id"], error=dict(code=-32000, message="PRIVATE_ERROR")))
            continue
        earlier = session
        number += 1
        if which != "reused" or session is None:
            session = "session-%d-%d" % (os.getpid(), number)
        current = "helium-low" if which == "low-only" else "helium"
        if which == "models-list":
            result = dict(sessionId=session, models=dict(availableModels=[dict(modelId="helium", name="Gemini Helium (Medium)"),
                                                                           dict(modelId="paid-other", name="Third-party model")]))
        else:
            result = dict(sessionId=session, configOptions=config())
    elif method == "session/set_config_option":
        assert params["sessionId"] == session and params["configId"] == "model"
        assert params["value"] in ("helium", "helium-low")
        append("models.jsonl", params["value"])
        if which == "refuse-model":
            current = "paid-other"
        else:
            current = params["value"]
        result = dict(configOptions=config())
    elif method == "session/set_model":
        assert params["sessionId"] == session and params["modelId"] == "helium"
        append("models.jsonl", params["modelId"])
        emit(dict(id=p["id"], result=None))
        continue
    elif method == "session/prompt":
        assert params["sessionId"] == session and len(params["prompt"]) == 1 and params["prompt"][0]["type"] == "text"
        append("prompts.jsonl", params["prompt"][0]["text"])
        if which == "tool":
            emit(dict(method="session/request_permission", id=80, params=dict(sessionId=session, options=[])))
            continue
        if which == "filesystem":
            emit(dict(method="fs/read_text_file", id=90, params=dict(sessionId=session, path="NEVER_READ")))
            continue
        if which == "tool-update":
            update("tool_call", title="NEVER_RUN")
            continue
        if which == "notify":
            emit(dict(method="PRIVATE_NOTICE", params={}))
            continue
        if which == "interrupted":
            print("PRIVATE_ERROR", file=sys.stderr)
            sys.exit(1)
        if which == "malformed":
            print("PRIVATE_ERROR", flush=True)
            continue
        if which == "quota":
            emit(dict(id=p["id"], error=dict(code=429, message="PRIVATE_ERROR RESOURCE_EXHAUSTED")))
            continue
        if which == "expired":
            emit(dict(id=p["id"], error=dict(code=401, message="PRIVATE_ERROR")))
            continue
        if which == "other-error":
            emit(dict(id=p["id"], error=dict(code=500, message="PRIVATE_ERROR")))
            continue
        if which == "wrong-session":
            update("agent_message_chunk", to="wrong", content=dict(type="text", text="PRIVATE_OTHER_CHAT"))
            continue
        if which == "image":
            update("agent_message_chunk", content=dict(type="image", data="PRIVATE"))
            continue
        if which == "model-change":
            update("config_option_update", configOptions=[dict(id="model", currentValue="paid-other")])
            continue
        if which == "partial":
            update("agent_message_chunk", content=dict(type="text", text="first"))
            continue
        if which in ("idle", "blank"):
            if which == "idle":
                update("agent_message_chunk", content=dict(type="text", text="first"))
            # Blank text is not activity. Thoughts and plans are (see "thinking"), so none are sent here.
            while True:
                update("agent_message_chunk", content=dict(type="text", text=" \n"))
                time.sleep(0.1)
        if which in ("thinking", "thinking-elsewhere"):
            # A model that thinks before it answers: a plan and seven thoughts, 0.2 s apart, come before the first
            # word. That is 1.6 s, longer than the checks' inactivity limit of 1 s. Thoughts of another chat are not
            # activity in this one.
            to = "wrong" if which == "thinking-elsewhere" else None
            for frame in range(8):
                time.sleep(0.2)
                if frame == 0:
                    update("plan", to=to, entries=[dict(content="PRIVATE_PLAN")])
                else:
                    update("agent_thought_chunk", to=to, content=dict(type="text", text="PRIVATE_THOUGHT"))
        if which == "slow":
            while True:
                update("agent_message_chunk", content=dict(type="text", text="more "))
                time.sleep(0.1)
        update("agent_thought_chunk", content=dict(type="text", text="PRIVATE_THOUGHT"))
        update("plan", entries=[dict(content="PRIVATE_PLAN")])
        if earlier:
            # Late metadata of a chat that has ended must not change this one.
            update("config_option_update", to=earlier, configOptions=[dict(id="model", currentValue="paid-other")])
        update("config_option_update", configOptions=config())
        answer = read("reply.txt", "Synthetic Gemini reply.")
        n = max(1, len(answer) // 2)
        for chunk in (answer[:n], answer[n:]):
            if chunk:
                update("agent_message_chunk", content=dict(type="text", text=chunk))
        result = dict(stopReason="max_tokens" if which == "short" else "end_turn")
    else:
        raise ValueError(method)
    emit(dict(id=p["id"], result=result))
