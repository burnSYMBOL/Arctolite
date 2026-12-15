# CLAUDE.md

Read **[AGENTS.md](AGENTS.md)** first: it is the onboarding for AI coding agents on Arctolite (what it is, repo
layout, how to build and test on any OS, conventions, the hard-won rules, how to add an app or a setting, releases).
The component map with file paths is **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

Quick reminders:
- `dotnet test tests/Arctolite.Tests` and `dotnet build src/ArctoliteLaunch -c Release` must pass.
- Logic goes in `src/Arctolite.Core` with tests; UI is code-only WPF in `src/ArctoliteLaunch`.
- Never freeze, style, template or WPF-animate the shared `Theme` brushes; never block the UI thread.
