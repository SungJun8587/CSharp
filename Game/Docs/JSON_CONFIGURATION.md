# JSON feature configuration

Feature files are copied beside the executable on build/publish. Edit the output copy or source template before building. Restart after edits. Missing files/keys retain original defaults; invalid JSON or wrong types throw when read. Existing server configuration files and command-line arguments are unchanged. Feature files are independent of --config. Do not commit real keys; restrict file permissions. No environment fallback for migrated features.

- GatewayServer.Features.json: Session, Account, World. Production mode still enforces single-account sessions. World endpoint must point to AccountServer when enabled.
- ZoneServer.Features.json: World, MultiGateway, Diagnostics. SecondaryGateways is a comma-separated endpoint string, not an array. Staging flags default false.
- GameViewer/Config/EngineSettings.json: EQ7 graphics, camera, GPU water, framebuffer, post processing and performance logging.
- RenderSnapshot.Features.json: snapshot settings retain original key names; flags are JSON booleans, other values strings/numbers/null.

EQ7 implements these graphics settings in EngineSettings.json. Test-only environment variables (including CORE_DATA_TEST_DB) remain unchanged to preserve explicit DB test opt-in and existing runner isolation. AccountServer configuration remains unchanged. WorldCoordinator remains removed.

Validation: static XML/JSON and migrated call/key checks only; .NET SDK unavailable. Existing Stage 8A runtime and asset limitations remain. Also fixed duplicate local name in MySQL regression test.
