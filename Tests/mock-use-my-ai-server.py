#!/usr/bin/python3
"""Use my AI fixture: the app-server protocol with synthetic accounts and no OpenAI calls or credentials.

The saved sign-in is CODEX_HOME/auth.json, as the real component keeps it, so it survives a restart of this process (a
second launch, or an updated component started from another path with the same CODEX_HOME). It names one of the synthetic
accounts below. CODEX_HOME/control.json, written by the driver, sets how account/read answers and which account a browser
sign-in completes as. Every request is logged to CODEX_HOME/requests.jsonl so that a driver can read what was sent.

The model choice and the allowance (interface of 0.177.1): model/list answers in two pages from MODELS, or from control's
"models"; control's "modelList": "error" makes it fail, "repeatCursor" gives the same nextCursor again, "numberCursor" gives a
number for it, and "endless" never ends. account/rateLimits/read answers control's "rateLimits" (or "rateLimitsRead": "error");
with control's "rateLimitsAfterRead" that answer is followed at once, in the same write, by an account/rateLimits/updated
notification. A question with FAIL_USAGE, FAIL_RATE, FAIL_OVERLOAD, FAIL_MODEL, FAIL_CAPACITY, FAIL_ATTEMPTS_429,
FAIL_ATTEMPTS_500 or FAIL_WORDS (no codexErrorInfo, only words) ends its turn as failed, as does one sent to a model named in
control's "withdrawn". A question with LIMITS_UPDATE gets control's "rateLimitsUpdate" as an account/rateLimits/updated
notification before its reply. control's "threadModel" is the model thread/start answers (null: none). control's
"threadStart": "error" makes thread/start fail, and "hold" delays its answer, so that a question stops before it is sent.
"""
import json, os, re, sys, threading, time
from pathlib import Path

home = Path(os.environ['CODEX_HOME'])
assert 'OPENAI_API_KEY' not in os.environ
# account/read paths of 0.177.1, as agreed with Windows: userId and workspaceRouting at the top level.
ACCOUNTS = {
    'a': {'email': 'researcher-a@example.invalid', 'userId': 'user-synthetic-a', 'workspace': 'workspace-synthetic-a', 'workspaceName': 'Example Lab'},
    # The same person and email in another workspace: a different recipient.
    'a2': {'email': 'researcher-a@example.invalid', 'userId': 'user-synthetic-a', 'workspace': 'workspace-synthetic-a2', 'workspaceName': 'Example Personal'},
    'b': {'email': 'researcher-b@example.invalid', 'userId': 'user-synthetic-b', 'workspace': 'workspace-synthetic-b', 'workspaceName': None},
    # An account the service does not identify: no email and no ids.
    'anonymous': {'email': None, 'userId': None, 'workspace': None, 'workspaceName': None},
    # Partial identity (Codex QA with Windows, 12 December 2026): the same email throughout, and only one of the ids.
    # With the user's id absent, the workspace's id changes (w1 to w2); with the workspace absent, the user's id changes.
    'w1': {'email': 'researcher-p@example.invalid', 'userId': None, 'workspace': 'workspace-synthetic-p1', 'workspaceName': None},
    'w2': {'email': 'researcher-p@example.invalid', 'userId': None, 'workspace': 'workspace-synthetic-p2', 'workspaceName': None},
    'u1': {'email': 'researcher-p@example.invalid', 'userId': 'user-synthetic-p1', 'workspace': None, 'workspaceName': None},
    'u2': {'email': 'researcher-p@example.invalid', 'userId': 'user-synthetic-p2', 'workspace': None, 'workspaceName': None},
    # Account a as before, but the workspace's id is no longer reported: a known part of the identity went.
    'a-unrouted': {'email': 'researcher-a@example.invalid', 'userId': 'user-synthetic-a', 'workspace': None, 'workspaceName': 'Example Lab'},
    # No ids at all, two emails.
    'n1': {'email': 'researcher-n@example.invalid', 'userId': None, 'workspace': None, 'workspaceName': None},
    'n2': {'email': 'researcher-o@example.invalid', 'userId': None, 'workspace': None, 'workspaceName': None},
}
REFUSED = {'code': -32603, 'message': 'Your access token could not be refreshed because your refresh token was revoked. Please log out and sign in again.'}
RELOGIN = {'code': -32600, 'message': 'Sign in again.', 'data': {'action': 'relogin'}}
OFFLINE = {'code': -32603, 'message': 'workspace routing discovery unauthorized (401)'}
# One page is two models: the list is read by following nextCursor. The hidden one must never be offered.
MODELS = [
    {'id': 'fixture-model', 'model': 'fixture-model', 'displayName': 'Fixture Large', 'description': 'The largest synthetic model.', 'hidden': False, 'isDefault': True},
    {'id': 'fixture-small-id', 'model': 'fixture-small', 'displayName': 'Fixture Small', 'description': 'A smaller synthetic model.', 'hidden': False, 'isDefault': False},
    {'id': 'fixture-hidden', 'model': 'fixture-hidden', 'displayName': 'Fixture Hidden', 'description': '', 'hidden': True, 'isDefault': False},
    {'id': 'fixture-mini', 'model': 'fixture-mini', 'displayName': 'Fixture Mini', 'description': '', 'hidden': False, 'isDefault': False},
]
# Different recommendations, a default model with a full range, and a model with no meaningful choice.
def efforts(*levels):
    return [{'reasoningEffort': level, 'description': f'Fixture {level} effort.'} for level in levels]
MODELS[0].update(defaultReasoningEffort='medium', supportedReasoningEfforts=efforts('low', 'medium', 'high', 'xhigh', 'max', 'ultra', 'persistent'))
MODELS[1].update(defaultReasoningEffort='low', supportedReasoningEfforts=efforts('low', 'high'))
MODELS[3].update(defaultReasoningEffort='low', supportedReasoningEfforts=efforts('low', 'ultra', 'persistent'))
FAILURES = {'FAIL_USAGE': 'usageLimitExceeded', 'FAIL_RATE': 'rateLimitExceeded', 'FAIL_OVERLOAD': 'serverOverloaded', 'FAIL_MODEL': 'modelNotFound',
            'FAIL_CAPACITY': 'policyCapacityUnavailable', 'FAIL_ATTEMPTS_429': {'responseTooManyFailedAttempts': {'httpStatusCode': 429}},
            'FAIL_ATTEMPTS_500': {'responseTooManyFailedAttempts': {'httpStatusCode': 500}}, 'FAIL_WORDS': 'none'}
thread_models = {}
lock = threading.Lock()
pending_tools = {}

def log(value):
    with (home / 'requests.jsonl').open('a') as f: f.write(json.dumps(value) + '\n')
def send(value):
    with lock:
        sys.stdout.write(json.dumps(value) + '\n'); sys.stdout.flush()
def notify(method, params): send({'method': method, 'params': params})
def held_response(gate, response):
    """Delay only this reply while the native test inspects the window. Sign Out can still finish."""
    end = time.monotonic() + 7
    while gate.exists() and time.monotonic() < end:
        time.sleep(.02)
    send(response)

def control():
    try: return json.loads((home / 'control.json').read_text())
    except FileNotFoundError: return {}
def signed_in():
    try: return json.loads((home / 'auth.json').read_text())['account']
    except FileNotFoundError: return None
def sign_in_as(name):
    (home / 'auth.json').write_text(json.dumps({'account': name}))
def change_account(to):
    """Another account signs in on this computer, or the account is signed out, or account/read starts failing."""
    if to == 'signed-out':
        (home / 'auth.json').unlink(missing_ok=True)
    elif to == 'offline':
        (home / 'control.json').write_text(json.dumps({**control(), 'accountRead': 'offline'}))
    else:
        sign_in_as(to)
    notify('account/updated', {'authMode': 'chatgpt'})

def account_result():
    name = signed_in()
    if name is None: return {'account': None}
    value = ACCOUNTS[name]
    account = {'type': 'chatgpt', 'planType': 'plus'}
    if value['email']: account['email'] = value['email']
    if value['workspaceName']: account['workspaceName'] = value['workspaceName']
    result = {'account': account}
    if value['userId']: result['userId'] = value['userId']
    if value['workspace']: result['workspaceRouting'] = {'chatgptAccountId': value['workspace']}
    return result

def login():
    time.sleep(.1)
    sign_in_as(control().get('loginAs', 'a'))
    notify('account/login/completed', {'loginId': 'fixture-login', 'success': True, 'error': None})

def latest_question(params):
    text = params['input'][0]['text']
    return json.loads(text.split('\n', 1)[1])['conversation'][-1]['text']

def reply(thread, turn, text):
    notify('item/agentMessage/delta', {'threadId': thread, 'turnId': turn, 'itemId': 'answer', 'delta': text})
    notify('item/completed', {'threadId': thread, 'turnId': turn, 'item': {'id': 'answer', 'type': 'agentMessage', 'text': text}})
    notify('turn/completed', {'threadId': thread, 'turn': {'id': turn, 'status': 'completed'}})

def hold_reply(thread, turn):
    """Part of a reply, then nothing until StatsDirect signs out (or 5 seconds pass); the rest arrives late and must be dropped."""
    notify('item/agentMessage/delta', {'threadId': thread, 'turnId': turn, 'itemId': 'answer', 'delta': 'EARLY_PART '})
    for _ in range(50):
        if signed_in() is None: break
        time.sleep(.1)
    time.sleep(.3)
    notify('item/agentMessage/delta', {'threadId': thread, 'turnId': turn, 'itemId': 'answer', 'delta': 'LATE_PART_FOR_THE_EARLIER_ACCOUNT'})
    notify('item/completed', {'threadId': thread, 'turnId': turn, 'item': {'id': 'answer', 'type': 'agentMessage', 'text': 'EARLY_PART LATE_PART_FOR_THE_EARLIER_ACCOUNT'}})
    notify('turn/completed', {'threadId': thread, 'turn': {'id': turn, 'status': 'completed'}})

def switch_during_reply(thread, turn, to, then_tool=False):
    """Part of a reply, then another account signs in on this computer; the rest arrives late and must be dropped."""
    notify('item/agentMessage/delta', {'threadId': thread, 'turnId': turn, 'itemId': 'answer', 'delta': 'EARLY_PART '})
    time.sleep(.3)
    change_account(to)
    time.sleep(.5)
    if then_tool:
        send({'id': 'late-tool', 'method': 'item/tool/call', 'params': {'threadId': thread, 'turnId': turn, 'callId': 'late-call',
              'tool': 'statsdirect_method_help', 'arguments': {'topic': 'paired'}, 'namespace': None}})
    notify('item/agentMessage/delta', {'threadId': thread, 'turnId': turn, 'itemId': 'answer', 'delta': 'LATE_PART_FOR_THE_EARLIER_ACCOUNT'})
    notify('item/completed', {'threadId': thread, 'turnId': turn, 'item': {'id': 'answer', 'type': 'agentMessage', 'text': 'EARLY_PART LATE_PART_FOR_THE_EARLIER_ACCOUNT'}})
    notify('turn/completed', {'threadId': thread, 'turn': {'id': turn, 'status': 'completed'}})

sequence = 0
for line in sys.stdin:
    request = json.loads(line)
    log(request)
    method = request.get('method'); params = request.get('params', {})
    if method == 'initialized': continue
    if method is None:
        # A response to a tool call this fixture made.
        continue
    if 'id' not in request: continue
    if method == 'initialize':
        assert params['capabilities'] == {'experimentalApi': True}, params
        result = {}
    elif method == 'account/read':
        mode = control().get('accountRead', 'ok')
        if mode in ('refused', 'relogin', 'offline'):
            send({'id': request['id'], 'error': {'refused': REFUSED, 'relogin': RELOGIN, 'offline': OFFLINE}[mode]}); continue
        result = account_result()
    elif method == 'account/login/start':
        result = {'type': 'chatgpt', 'loginId': 'fixture-login', 'authUrl': 'https://auth.openai.com/authorize?state=fixture'}
        threading.Thread(target=login).start()
    elif method == 'account/login/cancel': result = {}
    elif method == 'account/logout':
        (home / 'auth.json').unlink(missing_ok=True); result = {}
    elif method == 'model/list':
        assert signed_in() is not None
        assert set(params) <= {'cursor'}, params
        if control().get('modelList') == 'error':
            send({'id': request['id'], 'error': {'code': -32603, 'message': 'model catalog unavailable'}}); continue
        models = control().get('models', MODELS); first = int(params.get('cursor', '0')); kind = control().get('modelList')
        result = {'data': models[first:first + 2], 'nextCursor': str(first + 2) if first + 2 < len(models) else None}
        if kind == 'repeatCursor': result['nextCursor'] = '2'
        elif kind == 'numberCursor': result['nextCursor'] = 2
        elif kind == 'endless': result = {'data': [{'id': 'endless-%d' % first, 'model': 'endless-%d' % first, 'hidden': False, 'isDefault': False}], 'nextCursor': str(first + 1)}
    elif method == 'account/rateLimits/read':
        assert signed_in() is not None
        if control().get('rateLimitsRead') == 'error':
            send({'id': request['id'], 'error': {'code': -32603, 'message': 'usage service unavailable'}}); continue
        limits = control().get('rateLimits', {'limitId': 'codex', 'primary': None, 'secondary': None})
        result = {'ordinaryUsageAllowed': None, 'rateLimits': limits,
                  'rateLimitsByLimitId': {'codex': limits, 'codex_other': {'limitId': 'codex_other', 'primary': {'usedPercent': 77, 'windowDurationMins': 60, 'resetsAt': None}, 'secondary': None}}}
        after = control().get('rateLimitsAfterRead')
        if after is not None:
            # The answer and the update leave together, so StatsDirect reads them in one piece and in this order.
            with lock:
                sys.stdout.write(json.dumps({'id': request['id'], 'result': result}) + '\n'
                                 + json.dumps({'method': 'account/rateLimits/updated', 'params': {'rateLimits': after}}) + '\n')
                sys.stdout.flush()
            continue
    elif method == 'thread/start':
        assert 'effort' not in params and 'reasoningEffort' not in params
        if control().get('threadStart') == 'error':
            send({'id': request['id'], 'error': {'code': -32603, 'message': 'The conversation could not be opened.'}}); continue
        sequence += 1; result = {'thread': {'id': 'thread-%d' % sequence}, 'model': control().get('threadModel', params.get('model') or 'fixture-model')}
        thread_models[result['thread']['id']] = params.get('model')
        if control().get('threadStart') == 'hold':
            threading.Timer(1.5, send, [{'id': request['id'], 'result': result}]).start()
            continue
        switch = control().get('threadStartSwitchTo')
        if switch:
            # The account changes while the conversation is being opened: StatsDirect hears of it (account/read answers at
            # once) before this answer, which comes later.
            def late_thread(request_id, value, to):
                change_account(to); time.sleep(.6); send({'id': request_id, 'result': value})
            threading.Thread(target=late_thread, args=(request['id'], result, switch)).start()
            continue
    elif method == 'turn/start':
        assert signed_in() is not None
        assert 'reasoningEffort' not in params and ('effort' not in params or isinstance(params['effort'], str))
        thread = params['threadId']; turn = 'turn-' + thread
        question = latest_question(params)
        if 'HOLD_ACKNOWLEDGEMENT' in question:
            # The acknowledgement of this question is withheld while the gate file exists (the "stall turn" of Windows 5.4.11's
            # stand-in component): the test signs out at that moment. Later requests are still read and answered.
            def late_acknowledgement(request_id, turn):
                gate = home / 'hold-acknowledgement'; end = time.monotonic() + 15
                while gate.exists() and time.monotonic() < end: time.sleep(.02)
                send({'id': request_id, 'result': {'turn': {'id': turn, 'status': 'inProgress'}}})
            threading.Thread(target=late_acknowledgement, args=(request['id'], turn), daemon=True).start()
            continue
        send({'id': request['id'], 'result': {'turn': {'id': turn, 'status': 'inProgress'}}})
        switch = re.search(r'SWITCH_DURING_REPLY (\S+)', question)
        failure = next((info for word, info in FAILURES.items() if word in question), None)
        if thread_models.get(thread) in control().get('withdrawn', []): failure = 'modelNotFound'
        if 'LIMITS_UPDATE' in question:
            notify('account/rateLimits/updated', {'rateLimits': control()['rateLimitsUpdate']})
        if failure:
            notify('turn/completed', {'threadId': thread, 'turn': {'id': turn, 'status': 'failed', 'error': {
                'message': 'You have hit a usage limit (429). Your quota resets later.', 'codexErrorInfo': None if failure == 'none' else failure, 'additionalDetails': None}}})
        elif 'HOLD_REPLY' in question:
            threading.Thread(target=hold_reply, args=(thread, turn)).start()
        elif switch:
            threading.Thread(target=switch_during_reply, args=(thread, turn, switch.group(1), 'WITH_LATE_TOOL' in question)).start()
        else:
            reply(thread, turn, 'Reply from account %s.' % signed_in())
        continue
    elif method in ('turn/interrupt', 'thread/unsubscribe'): result = {}
    else: raise AssertionError('Unexpected call: ' + str(method))
    response = {'id': request['id'], 'result': result}
    gate = home / ('hold-' + method.replace('/', '-'))
    if gate.exists():
        threading.Thread(target=held_response, args=(gate, response), daemon=True).start()
    else:
        send(response)
