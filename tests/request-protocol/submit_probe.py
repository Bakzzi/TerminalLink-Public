"""Exercise actual Windows input and a private CLI in ConPTY against a loopback-only model."""
import argparse, ctypes as C, ctypes.wintypes as W, http.server, json, os, queue
from pathlib import Path
import subprocess, sys, threading, time, uuid
from conpty import Terminal, k, H

parser = argparse.ArgumentParser()
parser.add_argument("--codex", type=Path, required=True)
parser.add_argument("--writer", type=Path, required=True)
parser.add_argument("--desktop", action="store_true")
parser.add_argument("--commands", action="store_true", help="Verify native menu transitions and actual provider settings")
parser.add_argument("--requests", action="store_true", help="Actual async requests. Requires the test-hook connector and Release request-records fixture")
parser.add_argument("--photos", action="store_true", help="Verify actual image parts with the connector test build")
args = parser.parse_args()
if args.photos and (args.requests or args.commands or args.desktop):
    parser.error("--photos uses an isolated test-hook connector")
if args.requests and (args.desktop or args.commands):
    parser.error("--requests uses only the common connector worker")
binary, writer = (p.resolve(strict=True) for p in (args.codex, args.writer))
root = Path(__file__).resolve().parents[2] / "build" / "tests" / ("submit-" + uuid.uuid4().hex)
home, work = root / "home", root / "workspace"
home.mkdir(parents=True)
work.mkdir()
print("Isolated console", root.name, flush=True)
env = {name: value for name, value in os.environ.items()
       if name.upper() in {"WINDIR","SYSTEMROOT","SYSTEMDRIVE","TEMP","TMP","COMSPEC","PATH","PATHEXT","USERNAME","COMPUTERNAME","PROGRAMFILES"}}
env.update(CODEX_HOME=str(home), TERM="xterm-256color", HOME=str(home), USERPROFILE=str(home),
           APPDATA=str(home / "roaming"), LOCALAPPDATA=str(home / "local"))
version = subprocess.check_output([binary, "--version"], env=env, cwd=work, text=True).strip()
if version != "codex-cli 0.163.0" and not (args.requests and version == "codex-cli 0.177.4"):
    raise SystemExit("Review the local fixture before using a different CLI")
calls = queue.Queue()
settings = queue.Queue()

questions = [
    dict(title="첫째 질문입니다. " + "긴 문장을 여러 줄로 표시할 때 질문과 선택지가 올바르게 연결되는지 확인합니다. " * 3 + "어느 쪽인가요?", options=["처음", "중간", "마지막"]),
    dict(title="Which color?", options=["Red", "Blue"]),
    dict(title="Write a numbered response."),
]
if args.requests or args.photos:
    env["TERMINALLINK_TEST_BINDING_STORE"] = str(home / "links")
    env["TERMINALLINK_TEST_REQUEST_HOME"] = str(home)
class Provider(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        self.send_error(404)

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        messages = [m for m in body["input"] if m.get("role") == "user"]
        payload = [c.get("text") for c in messages[-1]["content"] if c.get("type") == "input_text"]
        # The pinned CLI also requests a generated title after each turn.
        # Only that documented fixture payload is excluded from the count.
        if not (not body.get("tools") and len(payload) == 1 and
                payload[0].startswith("Generate a concise, single-line task title")):
            settings.put((body["model"], (body.get("reasoning") or {}).get("effort")))
            if args.photos:
                calls.put((payload, sum(c.get("type") == "input_image" for c in messages[-1]["content"])))
            else:
                calls.put(payload)
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()
        def emit(value):
            self.wfile.write(("data: " + json.dumps(value) + "\n\n").encode())
            self.wfile.flush()
        response = {"id": "response_" + uuid.uuid4().hex, "object": "response"}
        emit({"type": "response.created", "response": dict(response, status="in_progress", output=[])})
        item = {"type": "message", "id": "msg_" + uuid.uuid4().hex, "role": "assistant",
                "content": [{"type": "output_text", "text": "Fixture received."}]}
        if args.requests and body.get("tools"):
            if getattr(self.server, "asked", False):
                # Do not end the outstanding turn while the other answers are being selected.
                time.sleep(40)
                return
            self.server.asked = True
            item = dict(type="function_call", id="fc_fixture", call_id="call_fixture",
                        name="request_user_input_async", arguments=json.dumps(dict(questions=questions)))
        for phase in ["added", "done"]:
            emit({"type": "response.output_item." + phase, "output_index": 0, "item": item})
        emit({"type": "response.completed", "response": dict(response, status="completed", output=[item],
              usage={"input_tokens": 1, "output_tokens": 1, "total_tokens": 2})})

provider = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Provider)
threading.Thread(target=provider.serve_forever, daemon=True).start()
(home / "config.toml").write_text(f"""model = "gpt-5.1-codex"
model_provider = "probe"
model_reasoning_effort = "low"
project_doc_max_bytes = 0
check_for_update_on_startup = false
[projects.'{work}']
trust_level = "trusted"
[model_providers.probe]
name = "Isolated loopback fixture"
base_url = "http://127.0.0.1:{provider.server_port}/v1"
wire_api = "responses"
requires_openai_auth = false
request_max_retries = 0
stream_max_retries = 0
[analytics]
enabled = false
[features]
shell_tool = false
plugins = false
remote_plugin = false
plugin_sharing = false
""", encoding="utf-8")
if args.commands or args.requests or args.photos:
    # No real model cache, credentials or network provider. Reproduce the
    # installed CLI's menu, including the second page of reasoning options.
    models = []
    for slug, label in [("gpt-6.3-astra", "GPT-6.3-Astra"), ("gpt-6.2-sol", "GPT-6.2-Sol")]:
        levels = ["low", "medium", "high", "xhigh", "max", "ultra"]
        if slug.endswith("astra"):
            levels.append("persistent")
        models.append(dict(
            slug=slug, display_name=label, description="test", default_reasoning_level="medium",
            supported_reasoning_levels=[dict(effort=e, description="test") for e in levels],
            shell_type="shell_command", visibility="list", supported_in_api=True, priority=len(models),
            base_instructions="Synthetic loopback replies", supports_reasoning_summaries=True,
            default_reasoning_summary="auto", support_verbosity=False,
            truncation_policy=dict(mode="tokens", limit=10000), supports_parallel_tool_calls=False,
            experimental_supported_tools=["request_user_input_async"] if args.requests else [], input_modalities=["text", "image"] if args.photos else ["text"]))
    catalog = home / "models.json"
    catalog.write_text(json.dumps(dict(models=models)), encoding="utf-8")
    config = home / "config.toml"
    original = config.read_text(encoding="utf-8")
    config.write_text(f"model_catalog_json = '{catalog}'\n" +
                      original.replace("gpt-5.1-codex", "gpt-6.3-astra").replace('"low"', '"xhigh"'),
                      encoding="utf-8")

tui = Terminal([sys.executable, str(Path(__file__).resolve().with_name("tui_entry.py")),
                str(binary), "--no-daemon", "--no-alt-screen", "-s", "read-only", "-a", "never"], work, env)
agent = None
try:
    for _ in range(70):
        time.sleep(.1)
        if b"to do anything" in b"".join(tui.chunks) or b"shortcuts" in b"".join(tui.chunks):
            break
        if not tui.alive():
            raise RuntimeError("isolated CLI exited during startup")
    assert tui.alive()
    time.sleep(.3)
    times = [C.c_ulonglong() for _ in range(4)]
    k.GetProcessTimes.argtypes = [H] + [C.POINTER(C.c_ulonglong)] * 4
    if not k.GetProcessTimes(tui.pi.process, *[C.byref(t) for t in times]):
        raise C.WinError()
    started = times[0].value + 504911232000000000
    agent = subprocess.Popen([str(writer), "--console-agent", str(tui.pi.pid), str(started)] +
                             ([] if args.desktop else ["Full" if args.commands or args.requests or args.photos else "None"]), cwd=work, env=env,
                             creationflags=subprocess.CREATE_NO_WINDOW,
                             stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
    receipts = queue.Queue()
    frames = []
    def observe():
        for line in agent.stdout:
            data = json.loads(line)
            if args.requests and "frame" in data:
                frames.append(data["frame"])
            if args.commands and "frame" in data:
                frames.append(data["frame"]["text"])
            if "notificationResult" in data or "error" in data:
                receipts.put(data)
    threading.Thread(target=observe, daemon=True).start()
    if args.photos:
        import base64
        tui.write(b"prepare fixture")
        time.sleep(.35)
        tui.write(b"\r")
        assert calls.get(timeout=10) == (["prepare fixture"], 0)
        time.sleep(1)
        records = list((home / "sessions").rglob("rollout-*.jsonl"))
        assert len(records) == 1
        thread = records[0].stem[-36:]
        paths = []
        for _ in range(4):
            path = home / (uuid.uuid4().hex + ".png")
            path.write_bytes(base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="))
            paths.append(str(path))
        for number, count in enumerate((1, 4, 3, 1)):
            caption = f"이미지 확인 {number}"
            req = str(uuid.uuid4())
            message = dict(op="imageInput", request=req, paths=paths[:count], text=caption, thread=thread)
            agent.stdin.write((json.dumps(message) + "\n").encode())
            agent.stdin.flush()
            reply = receipts.get(timeout=42)
            assert reply.get("ok") and reply.get("notificationResult") == req, reply
            parts, actual = calls.get(timeout=10)
            assert actual == count and parts[-1].endswith(caption), (count, actual, parts[-1][-30:])
            time.sleep(.65)
            assert calls.empty() and receipts.empty(), "duplicate dispatch"
            print("PASS one dispatch", number, "images", count, "caption accepted", flush=True)
        raise SystemExit(0)
    if args.requests:
        cursor_reader = Path(__file__).resolve().parents[2] / "tests/request-records/bin/Release/net10.0/Fixture.exe"
        tui.write(b"test request")
        time.sleep(.45)
        tui.write(b"\r")
        for _ in range(100):
            if frames and "to answer" in frames[-1]["text"]:
                break
            time.sleep(.06)
        frame = frames[-1]
        assert "to answer" in frame["text"], frame["text"][-800:]
        path, = home.glob("sessions/**/*.jsonl")
        # Only the disposable child CLI attached to our own private ConPTY.
        pid, = [i for i in frame["peers"] if i not in (tui.pi.pid, agent.pid)]
        k.OpenProcess.restype = H
        handle = k.OpenProcess(4096, False, pid)
        try:
            if not k.GetProcessTimes(handle, *[C.byref(t) for t in times]):
                raise C.WinError()
        finally:
            k.CloseHandle(H(handle))
        identity = frame["session"] + "/" + str(pid) + ":" + str(times[0].value + 504911232000000000)
        expected = []
        for index, choice, text in [(1, 1, ""), (2, -1, "1. 직접 입력한 답변"), (0, -1, "한글 입력 확인")]:
            cursor = json.loads(subprocess.check_output([cursor_reader, "--fixture-cursor", path], env=env))
            question = questions[index]
            options = question.get("options", [])
            nonce = str(uuid.uuid4())
            command = dict(op="notificationInput", request=nonce, kind="request", thread=cursor["Thread"],
                           requestKey="call_fixture:" + str(index), question=question["title"],
                           choices=options + ["직접 입력"] if options else [], choice=choice, text=text,
                           confirmReceipt=True, resumeRequest=dict(Identity=identity, Cursor=cursor, Daemon=""))
            begin = time.monotonic()
            agent.stdin.write((json.dumps(command) + "\n").encode())
            agent.stdin.flush()
            result = receipts.get(timeout=20)
            assert result.get("notificationResult") == nonce and result.get("delivery") == "Accepted", (result, frames[-1]["text"][-900:])
            expected.append((index, options[choice] if choice >= 0 else text))
            print("PASS one write", version, index, round(time.monotonic() - begin, 3), flush=True)
        time.sleep(.45)
        received = []
        for line in path.read_text(encoding="utf-8").splitlines():
            p = json.loads(line)["payload"]
            if p.get("role") != "user":
                continue
            for part in p["content"]:
                text = part.get("text", "")
                if text.startswith("<send_user_message_question_reply>"):
                    for reply in json.loads(text.split(">", 1)[1].rsplit("<", 1)[0]):
                        received.append((json.loads(reply["questionItemId"])[2], reply["answer"]))
        assert received == expected and "Queued follow-up inputs" not in frames[-1]["text"][-600:], received
        print("PASS exact receipts, no duplicates or stale requests", flush=True)
        sys.exit(0)
    if args.commands:
        def write(op, **payload):
            agent.stdin.write((json.dumps(dict(op=op, **payload)) + "\n").encode())
            agent.stdin.flush()

        def wait_view(fragment, after=0):
            for _ in range(90):
                if len(frames) > after and fragment in frames[-1]:
                    return
                time.sleep(.05)
            raise AssertionError(("missing CLI view", fragment, len(frames)-after, frames[-1][-800:] if frames else "no frame"))

        def control(text, marker=None):
            before = len(frames)
            nonce = str(uuid.uuid4())
            started = time.monotonic()
            write("notificationInput", kind="codexCommand", text=text, request=nonce)
            result = receipts.get(timeout=12)
            assert result.get("notificationResult") == nonce and result.get("ok"), (result, frames[-1][-650:])
            if marker:
                wait_view(marker, before)
            if text != "/compact":
                assert calls.empty(), "command reached model as a prompt"
            print("PASS native control", text, flush=True)
            if text.startswith("/model "):
                print("Verified setting receipt in %.1f ms" % ((time.monotonic() - started) * 1000), flush=True)
                return result.get("setting")
            assert result.get("setting") is None

        def close_popup(key):
            before = len(frames)
            write("key", key=key)
            wait_view("Ask Codex to do anything", before)
            assert "esc close" not in frames[-1]

        wait_view("Ask Codex to do anything")
        # The CLI stores its screen reader detection on first launch.
        initial_config = config.read_bytes()
        for i, (intent, model, effort) in enumerate([
            ("/model gpt-6.2-sol", "gpt-6.2-sol", "medium"),
            ("/model gpt-6.3-astra", "gpt-6.3-astra", "medium"),
            ("/model --reasoning=high", "gpt-6.3-astra", "high"),
            ("/model gpt-6.2-sol --reasoning=xhigh", "gpt-6.2-sol", "xhigh"),
            ("/model --reasoning=max", "gpt-6.2-sol", "max"),
        ]):
            receipt = control(intent)
            assert receipt and receipt["confirmedAt"] > 0 and (receipt["model"], receipt["effort"]) == (model, effort), receipt
            prompt = "check-" + str(i)
            nonce = str(uuid.uuid4())
            write("notificationInput", kind="nativeMessage" if args.desktop else "message", request=nonce, text=prompt)
            result = receipts.get(timeout=10)
            assert result.get("ok") and result.get("notificationResult") == nonce, result
            assert calls.get(timeout=6) == [prompt]
            observed = settings.get(timeout=1)
            assert observed == (model, effort), (observed, model, effort)
            time.sleep(.55)
            print("PASS next turn", *observed, flush=True)
        assert config.read_bytes() == initial_config, "changed global model defaults"
        control("/status", "Token usage:")
        control("/help", "? / esc close")
        close_popup("ESC")
        def keep_menu(marker):
            # InputWritten used to mean that Enter selected the highlighted
            # setting, even though the entire user message had disappeared.
            before = len(frames)
            nonce = str(uuid.uuid4())
            write("notificationInput", kind="nativeMessage" if args.desktop else "message",
                  request=nonce, text="전송할 한글 메시지")
            reply = receipts.get(timeout=6)
            assert reply.get("notificationResult") == nonce and not reply.get("ok"), reply
            assert "선택 메뉴" in reply.get("message", ""), reply
            time.sleep(.4)
            assert len(frames) >= before and marker in frames[-1] and calls.empty()
            assert "전송할 한글 메시지" not in (home / "history.jsonl").read_text(encoding="utf-8")
            print("PASS stayed in selection, no implicit Enter", marker, flush=True)

        control("/model", "Select Model and Effort")
        keep_menu("Select Model and Effort")
        close_popup("ESC")
        before = len(frames)
        tui.write(b"/permissions")
        time.sleep(.4)
        tui.write(b"\r")
        wait_view("Update Model Permissions", before)
        keep_menu("Update Model Permissions")
        close_popup("ESC")
        nonce = str(uuid.uuid4())
        prompt = "메뉴 닫은 뒤 한 번만"
        write("notificationInput", kind="nativeMessage" if args.desktop else "message", request=nonce, text=prompt)
        reply = receipts.get(timeout=6)
        assert reply.get("notificationResult") == nonce and reply.get("ok"), reply
        assert calls.get(timeout=6) == [prompt]
        time.sleep(.55)
        assert calls.empty()
        assert [json.loads(line)["text"] for line in (home / "history.jsonl").read_text(encoding="utf-8").splitlines()].count(prompt) == 1
        print("PASS one exact submit after closing selection", flush=True)
        control("/diff", "q close")
        close_popup("Q")
        control("/resume", "Resume a previous session")
        close_popup("ESC")
        control("/compact")
        # Native compact sends its own summary prompt. Confirm its actual
        # transcript effect as well as absence of any slash command turn.
        summary = calls.get(timeout=6)
        assert summary and not any(s.startswith("/") for s in summary), summary
        for _ in range(50):
            records = [json.loads(line) for path in (home / "sessions").rglob("*.jsonl")
                       for line in path.read_text(encoding="utf-8").splitlines() if line.endswith("}")]
            if any(r["type"] == "compacted" for r in records):
                break
            time.sleep(.1)
        assert any(r["type"] == "compacted" for r in records), "no native compaction"
        prompts = [part["text"] for r in records if r["type"] == "event_msg"
                   and r["payload"]["type"] == "item_completed" and r["payload"]["item"]["type"] == "UserMessage"
                   for part in r["payload"]["item"]["content"] if part["type"] == "text"]
        assert prompts == ["check-" + str(i) for i in range(5)] + [prompt] and calls.empty(), prompts
        print("PASS session-only settings and no leaked command prompts", flush=True)
        sys.exit(0)
    history = []
    def expect(text, channel):
        received = calls.get(timeout=6)
        assert received == [text], "loopback user text changed"
        time.sleep(.55)
        history.append(text)
        assert calls.empty(), "extra model input"
        persisted = [json.loads(line)["text"] for line in (home / "history.jsonl").read_text(encoding="utf-8").splitlines()]
        assert persisted == history, "unexpected CLI submission history"
        print("PASS", channel, "one turn and one exact history entry, chars", len(text), flush=True)

    for text in ["첫 질문입니다", "둘째 질문입니다\n한글과 English 🐱", "같은 문장", "같은 문장"]:
        nonce = str(uuid.uuid4())
        message = dict(op="notificationInput", kind="nativeMessage" if args.desktop else "message",
                       request=nonce, text=text)
        agent.stdin.write((json.dumps(message) + "\n").encode())
        agent.stdin.flush()
        result = receipts.get(timeout=10)
        if result.get("notificationResult") != nonce or not result.get("ok"):
            raise AssertionError(str(result)[:160])
        expect(text, writer.name)
    # Windows ConPTY is sensitive to incomplete escape sequences. Model the
    # writer with whole paste frames and a separate Enter, then measure two
    # negative controls without ever sending a second Enter into the draft.
    text = "지연된 입력\n한 번만 제출"
    packet = b"\x1b[200~" + text.encode("utf-8") + b"\x1b[201~"
    tui.write(packet)
    time.sleep(.35)
    tui.write(b"\r")
    expect(text, "VT complete frame with separated Enter")

    # Deliberately bypass the writer for the last input. These controls
    # measure platform-dependent behavior; neither is acceptance evidence.
    if args.desktop:
        for i in range(0, len(packet), 3):
            tui.write(packet[i:i + 3])
        time.sleep(.35)
        tui.write(b"\r")
    else:
        tui.write(packet + b"\r")
    try:
        received = calls.get(timeout=2)
        result = "accepted" if received == [text] else "altered"
    except queue.Empty:
        result = "no submission observed"
    print("CONTROL", "split marker" if args.desktop else "coalesced Enter", result, flush=True)
finally:
    if agent is not None and agent.poll() is None:
        agent.stdin.close()
        try:
            agent.wait(timeout=4)
        except subprocess.TimeoutExpired:
            agent.terminate()
            agent.wait(timeout=4)
    tui.close()
    provider.shutdown()
    provider.server_close()
