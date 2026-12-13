# Hakonexa - WSL Containers Manager

[日本語版 README](README.ja.md)

> Note: Linked repository Markdown documents are currently mostly written in Japanese.

Hakonexa - WSL Containers Manager is a WinUI / .NET desktop application for managing
containers on WSL (Windows Subsystem for Linux). It targets the new **WSL Containers**
platform (`wslc` CLI / WSL Container API, Public Preview) and aims to provide a native
Windows experience for day-to-day container, image, volume, network, log, shell, and WSL
resource management.

This repository is also a small experiment in using the combination of .NET Agents skills and
WinUI Agents skills to build a real desktop application with the GitHub Copilot app.

## Screenshot

![Hakonexa dashboard screenshot](docs/assets/screenshots/hakonexa-dashboard.png)

## Current status

The application is no longer just a scaffold. The solution contains the clean architecture
projects and implements the main WinUI shell plus management screens for:

- dashboard summary and running container resource usage
- container list, start, stop, restart, delete, details, logs, and interactive exec shell
- image list, pull, run, and remove
- volume list, create, and remove
- network list, create, and remove
- settings for WSL integration status and WSL resource limits

The managed platform, WSL Containers, is still in Public Preview, so runtime behavior and
APIs may change. See [`docs/reference/wsl-containers-platform.md`](docs/reference/wsl-containers-platform.md)
for the current platform notes and primary references.

## Simple shell and Terminal

From a container row's **…** menu, choose **Shell** for a command textbox
and output in the main window. The editor and **Send** stay below the scrollable
output; **Terminal ↗** stays in the header and opens an independent terminal window
for that target. The **…** header menu contains command history, **Disconnect**,
connection/privacy information, and **Hide panel (keep connection)**.
The simple shell retains its Enter handling and process-only command history.
Sent commands appear as semibold `> command` rows in the bounded output, before
output caused by that send, even when the command produces no output. Pending
and failed sends are labeled explicitly. These rows record delivery, not completion,
exit status, or a working-directory prompt; a streaming shell does not provide
per-command result boundaries. They may contain secrets and are kept only in app
memory for the current exec connection, independently of history. Hiding/reopening
the panel keeps them; disconnect, exec exit, or a new connection removes them.
Clearing command history does not clear the output.
Details and Logs use a separate, bounded expandable area while Shell is visible;
at small heights they yield to the editor. Hide Shell to give those panels the full area.
Sending a command scrolls to the latest entry and follows subsequent output.
Scroll upward to read earlier output without being pulled back; **Jump to latest**,
scrolling back to the bottom, or sending another command resumes following.
The input stays fixed, and reading position is retained while its output remains in the buffer.
The two modes do **not** share working directory, environment variables, or running
commands. Opening, hiding, or disconnecting one mode does not stop the other.

The native layout regression checks 960×720, 820×600 and 720×480 effective window
sizes with titlebar space, a long target/error, and simultaneous Details/Logs.
These are layout checks, not a guarantee for every monitor DPI or Windows text size.
Main, Terminal, and Logs caption buttons follow each window's Light/Dark theme.
Inactive caption glyphs use the title's semantic foreground rather than a pale
system accent; hover, pressed, and close-button feedback remain Windows-standard.

Each mode reuses its own live connection to the same target. Selecting another
target asks you to **Disconnect and switch**, showing both container names and IDs;
Cancel keeps the existing connection, input, and output. Stopped or missing targets
are rejected before disconnecting the current session where possible. If connection
fails after an approved switch, the old session is not restored.

Terminal uses the existing `wslc` backend with a real container TTY (`exec -it`),
ConPTY, and a locally bundled xterm.js renderer. It requires the **Microsoft Edge
WebView2 Evergreen Runtime**; a missing runtime is reported rather than silently
falling back to the independent simple shell. No CDN or Node.js runtime is needed.
After a renderer/runtime failure, resolve the reported error and restart Hakonexa
before reconnecting; the failed renderer cannot silently continue the exec.

Type directly into the terminal. The container shell handles arrows, Tab, and
history; Ctrl+C interrupts and Ctrl+D sends EOF. Ctrl+Shift+C copies the selection,
Ctrl+Shift+V requests a confirmed paste, and Ctrl+Shift+Escape leaves the terminal.
The terminal window and its header show the target name, short ID, and purpose.
Interaction takes place in one dedicated window using the standard WinUI WebView2 control.
While another application window remains, closing or hiding the terminal preserves
the same window, parser, screen, and exec for reopening; **Disconnect** disconnects
the exec. Closing the last visible Hakonexa window shuts down all sessions and
closes hidden windows too. Hakonexa does not record Terminal command history, but the shell
may save it inside the container.

The pinned xterm.js/fit addon and their MIT notices are committed under
`src\WslContainersDesktop.App\Terminal\vendor` and included in MSIX. Normal .NET
builds use these offline files. To refresh after reviewing dependency changes, run
`npm ci --ignore-scripts` then `node vendor.mjs` in
`src\WslContainersDesktop.App\Terminal`; commit the lockfile, assets, and notices together.

## Architecture

The repository follows a clean architecture-oriented four-layer structure:

| Layer | Responsibility |
|---|---|
| Domain | Entities, value objects, and domain rules |
| Application | Use cases and interfaces for external dependencies |
| Infrastructure | `wslc` CLI integration and concrete system I/O |
| Presentation | Reactor components/Hooks for all screens, immutable shared state and runtime owners, WinUI hosts/interop, navigation, localization, and DI composition |

See [`docs/design/architecture-overview.md`](docs/design/architecture-overview.md) for the
current architecture snapshot and [ADR-0005](docs/adr/0005-adopt-clean-architecture-layering.md)
for the layering decision.

## Documentation

| Directory | Contents |
|---|---|
| [`docs/specs/`](docs/specs/README.md) | Feature specifications: what the app should do |
| [`docs/design/`](docs/design/README.md) | Current design snapshots |
| [`docs/adr/`](docs/adr/README.md) | Architecture Decision Records |
| [`docs/reference/`](docs/reference/README.md) | External platform references, including WSL Containers |
| [`docs/privacy-policy.md`](docs/privacy-policy.md) | Privacy policy for Microsoft Store submission |

## Development with AI coding agents

This repository is designed to be developed with GitHub Copilot CLI and other AI coding
agents. Lightweight TDD, ADR, design principles, and runtime-first model selection are
documented in [`AGENTS.md`](AGENTS.md). There are no repository-specific agents. Important
changes receive an independent read-only review using built-in agents when needed; the
only repository-specific skill is the Store release procedure.

## Building and testing

Build and test on a Windows host that natively matches the target architecture. No additional
MSBuild properties are required.

```powershell
# ARM64
dotnet build WslContainersDesktop.slnx -p:Platform=ARM64
dotnet test tests\WslContainersDesktop.App.Tests\WslContainersDesktop.App.Tests.csproj -p:Platform=ARM64

# x64
dotnet build WslContainersDesktop.slnx -p:Platform=x64
dotnet test tests\WslContainersDesktop.App.Tests\WslContainersDesktop.App.Tests.csproj -p:Platform=x64
```

## Copilot CLI plugin setup

The repository workflow expects the following Copilot CLI plugins/marketplaces. These are
user-level Copilot CLI settings, so they are not restored automatically by cloning the repo.

```powershell
copilot plugin marketplace add dotnet/skills
copilot plugin install dotnet@dotnet-agent-skills
copilot plugin install dotnet-test@dotnet-agent-skills
copilot plugin install dotnet-msbuild@dotnet-agent-skills
copilot plugin install dotnet-nuget@dotnet-agent-skills
copilot plugin install microsoftdocs/mcp
```

Run the `copilot plugin install` commands one at a time. Running several installs in
parallel can corrupt the marketplace clone used by Copilot CLI.

The `winui` and `dotnet` plugins from the awesome-copilot marketplace are expected to be
installed separately in each development environment.
