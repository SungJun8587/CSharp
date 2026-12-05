"""Staging-only HTTPS integration test for stage 7D shared tickets."""
import argparse
import concurrent.futures
import getpass
import json
import math
import os
import ssl
import time
import urllib.request
import urllib.error
import urllib.parse


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def endpoint(value):
    p = urllib.parse.urlsplit(value)
    if p.scheme != 'https' or not p.hostname or p.username or p.password or p.query or p.fragment or p.path not in ('', '/'):
        raise argparse.ArgumentTypeError('Expected HTTPS origin without credentials or path')
    return value.rstrip('/')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--a', required=True, type=endpoint)
    parser.add_argument('--b', required=True, type=endpoint)
    parser.add_argument('--name', required=True)
    parser.add_argument('--ca')
    parser.add_argument('--workers', type=int, default=16, choices=range(2, 33), metavar='2..32')
    parser.add_argument('--rounds', type=int, default=3, choices=range(1, 11), metavar='1..10')
    parser.add_argument('--confirm-staging', action='store_true', required=True)
    args = parser.parse_args()
    if args.a == args.b:
        parser.error('Use two distinct AccountServer origins')
    password = getpass.getpass('Staging account password: ')
    key = os.environ.get('GAME_ACCOUNT_GATEWAY_KEY') or getpass.getpass('Gateway key: ')
    context = ssl.create_default_context(cafile=args.ca)
    timings = []

    def post(base, path, body, internal=False, wrong_key=False):
        headers = {'Content-Type': 'application/json'}
        if internal:
            headers['X-Gateway-Key'] = 'invalid-test-key' if wrong_key else key
        request = urllib.request.Request(base + path, json.dumps(body).encode(), headers, method='POST')
        opener = urllib.request.build_opener(NoRedirect(), urllib.request.HTTPSHandler(context=context))
        start = time.monotonic()
        try:
            with opener.open(request, timeout=10) as response:
                data = json.loads(response.read(65536))
                return response.status, data, (time.monotonic() - start) * 1000
        except urllib.error.HTTPError as exc:
            return exc.code, {}, (time.monotonic() - start) * 1000

    def require(condition, label):
        if not condition:
            raise RuntimeError(label)
        print('PASS:', label, flush=True)

    def issue(base, token=None):
        body = {'name': args.name, 'password': password, 'remoteKey': 'staging-test'} if token is None else {'token': token, 'remoteKey': 'staging-test'}
        status, data, elapsed = post(base, '/auth/login' if token is None else '/auth/token', body)
        require(status == 200 and data.get('result') == 0 and data.get('accountId', 0) > 0 and len(data.get('ticket', '')) == 71, 'ticket issuance')
        return data

    def consume(base, ticket, wrong=False):
        return post(base, '/internal/auth/ticket', {'token': ticket, 'remoteKey': 'staging-test'}, True, wrong)

    first = issue(args.a)
    token, account = first['token'], first['accountId']
    require(consume(args.b, first['ticket'], True)[0] == 403, 'invalid internal key rejected')
    status, data, _ = consume(args.b, first['ticket'])
    require(status == 200 and data.get('result') == 0 and data.get('accountId') == account, 'A issues / B consumes')
    status, data, _ = consume(args.a, first['ticket'])
    require(status == 200 and data.get('result') == 6, 'replay rejected')
    for round_no in range(args.rounds):
        ticket = issue(args.b, token)['ticket']
        with concurrent.futures.ThreadPoolExecutor(max_workers=args.workers) as pool:
            results = list(pool.map(lambda i: consume(args.a if i % 2 else args.b, ticket), range(args.workers)))
        timings.extend(r[2] for r in results)
        require(all(s == 200 and d.get('result') in (0, 6) for s, d, _ in results), 'race responses valid')
        require(sum(d.get('result') == 0 for _, d, _ in results) == 1 and all(d.get('accountId') == account for _, d, _ in results if d.get('result') == 0), f'round {round_no + 1}: exactly one consumer')
    expired = issue(args.a, token)['ticket']
    print('Waiting 32 seconds for expiration...', flush=True)
    time.sleep(32)
    status, data, _ = consume(args.b, expired)
    require(status == 200 and data.get('result') == 6, 'expired ticket rejected')
    timings.sort()
    print(f'Race requests: {len(timings)}, p50={timings[math.ceil(len(timings)*.5)-1]:.1f} ms, p95={timings[math.ceil(len(timings)*.95)-1]:.1f} ms, p99={timings[math.ceil(len(timings)*.99)-1]:.1f} ms')


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        # Avoid dumping HTTP bodies, credentials, tokens or request headers.
        print('FAIL:', str(exc) if type(exc) is RuntimeError else type(exc).__name__)
        raise SystemExit(1)
