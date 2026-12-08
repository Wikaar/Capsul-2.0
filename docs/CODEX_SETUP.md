# Codex browser sign-in

Capsule 2.0 can use OpenAI Codex as its primary text brain through the official Codex App Server. This uses ChatGPT account sign-in in a browser; it does not require an OpenAI Platform API key.

## Install the Codex CLI

On Windows, install the standalone Codex CLI using the official PowerShell installer:

```powershell
Invoke-WebRequest -UseBasicParsing -Uri 'https://chatgpt.com/codex/install.ps1' -OutFile '.\codex-install.ps1'
powershell -ExecutionPolicy Bypass -File .\codex-install.ps1
```

Alternatively, if Node.js and npm are installed:

```powershell
npm install -g @openai/codex
```

Open a new PowerShell window and verify that the command is available:

```powershell
codex --version
codex app-server --help
```

## Connect Capsule

1. Start Capsule 2.0.
2. Press **CONNECT CODEX**.
3. Capsule starts `codex app-server` locally and requests ChatGPT browser sign-in.
4. Complete sign-in in the browser. The app-server receives the local OAuth callback.
5. Return to Capsule. The provider status should show **CODEX CONNECTED**.
6. Codex is saved as the primary provider in Capsule settings and will be selected on the next launch.

If the Codex CLI was installed while Capsule was already open, close Capsule and start it again so the updated Windows PATH is inherited.

## Authentication and storage

- Capsule uses the official `account/login/start` ChatGPT browser flow from Codex App Server.
- The app-server owns OAuth callback handling, token refresh and credential persistence.
- Capsule never reads, copies, exports or writes Codex OAuth tokens.
- Codex stores its credentials in its own user profile under the Codex home directory / OS credential store.
- Do not copy, publish or share Codex credential files. Treat them like passwords.
- To disconnect the Codex account, use the official Codex CLI command `codex logout`; then reconnect from Capsule if needed.

## Runtime model

Capsule launches `codex app-server` as a local child process and communicates over its newline-delimited JSON-RPC stdio transport. A Codex thread is kept for the lifetime of the Capsule process; Capsule also persists its own conversation transcript.

The current integration uses a read-only sandbox and does not auto-approve write or command-execution requests. This is intentionally conservative. It makes Codex the conversational brain without silently granting unrestricted access to the computer.

## Important compatibility note

Codex App Server is currently documented as an experimental CLI surface. Keep the Codex CLI updated and expect the protocol to evolve. If a future CLI release changes the app-server protocol, Capsule may need an adapter update.

Official references:
- [Codex CLI installation and quickstart](https://learn.chatgpt.com/docs/cli)
- [Codex App Server protocol](https://learn.chatgpt.com/docs/app-server)
- [ChatGPT browser authentication](https://learn.chatgpt.com/docs/auth?surface=cli)
