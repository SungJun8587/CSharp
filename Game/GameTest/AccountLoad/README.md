# Stage 7E — shared ticket integration test
Requires Python 3.9+, two HTTPS AccountServer instances using the same staging primary database, migration 021, same auth secret and gateway key, and an existing dedicated staging account. Never run against production. TLS verification is mandatory; use --ca for a private CA PEM. Password and key are prompted without echo (key may also come from GAME_ACCOUNT_GATEWAY_KEY).

From Game:

    python GameTest/AccountLoad/test_auth.py --a https://localhost:7443 --b https://localhost:7444 --name loadtest --confirm-staging

Default 3 rounds of 16 concurrent consumers. Each round requires exactly one success and all other responses InvalidToken. Busy is a test failure, not counted as a successful rejection. Includes wrong internal key, cross-instance consumption, replay and expiry. Exit 1 on failure. No automatic retries. Percentiles include HTTPS connection establishment and rejected requests; not game CCU or sustained throughput measurements. Use separate trusted staging hosts for realistic network measurements. Does not test Gateway or ZoneServer, restart recovery or DB failover. No changes to production code or schema.
