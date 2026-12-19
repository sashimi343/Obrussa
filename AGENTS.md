# AGENTS.md

## Project overview

Obrussa is a set of tools that measure the quality of .NET + xUnit tests and fail CI when it falls short of the thresholds. It provides:

- A dotnet tool (`Sashimi343.Obrussa`, command `obrussa`) with the subcommands `check` (static checks of tests), `coverage` (per-project branch coverage), `mutation` (per-project Stryker.NET mutation score) and `matrix` (prints the projects and their settings as JSON)
- Composite GitHub Actions that run these checks in CI
- An AI agent skill (`plugins/obrussa/skills/obrussa`) that guides improving test quality, distributed as a Claude Code plugin

Exit codes of the tool: 0 passed, 1 failed, 2 invalid usage or input. See [docs/en](docs/en) for the details of the commands, the static checks, `obrussa.json` and the actions.

The repository tests itself with its own tool and actions (see `.github/workflows/ci.yml`).

## Directory structure

```
.
├── src/Obrussa/              # The dotnet tool (CLI)
│   ├── README.md             # README of the NuGet package (minimal, links to the repository)
│   ├── Program.cs, Cli.cs    # Entry point and argument handling
│   ├── ObrussaConfig.cs      # obrussa.json loading
│   ├── StaticCheck.cs        # obrussa check
│   ├── CoverageCheck.cs      # obrussa coverage
│   ├── MutationSummary.cs    # obrussa mutation
│   └── Matrix.cs             # obrussa matrix
├── tests/Obrussa.Tests/      # xUnit tests of the tool
├── actions/                  # Composite GitHub Actions (coverage, mutation, static-check)
├── .claude-plugin/marketplace.json  # Claude Code marketplace listing the obrussa plugin
├── plugins/obrussa/          # Claude Code plugin
│   ├── .claude-plugin/plugin.json  # Plugin manifest (version updated by scripts/Release.cs)
│   └── skills/obrussa/       # AI agent skill (SKILL.md, references/, scripts/)
├── scripts/Release.cs        # Release helper used by the release workflows
├── .github/workflows/
│   ├── ci.yml                # CI: actionlint, test quality, plugin validation, mutation testing (check-success is the required check)
│   ├── prepare-release.yml   # Manual: release branch, draft release and pull request for a version
│   └── release.yml           # On main: publishes to NuGet and publishes the draft release (creates the v* tag)
├── Obrussa.slnx              # Solution
├── Directory.Build.props     # Shared MSBuild properties
├── Directory.Packages.props  # Central package versions
├── dotnet-tools.json         # Local tools: dotnet-coverage, reportgenerator, dotnet-stryker
├── global.json               # .NET SDK version and test runner (Microsoft.Testing.Platform)
├── stryker-config.json       # Stryker.NET settings
├── README.md / README.ja.md  # Overview and quick start (English / Japanese)
├── docs/{en,ja}/             # Reference: commands.md, static-checks.md, configuration.md, github-actions.md
```

## Language policy

- Documentation (the README and `docs/`): write both English (`README.md`, `docs/en/`) and Japanese (`README.ja.md`, `docs/ja/`) with the same file names and structure, and keep them in sync when changing either.
- Conversation with the user (chat, etc.): use the user's native language.
- Everything else (code comments, commit messages, PR titles and descriptions, etc.): English.

## Documentation

The README holds only the overview, the quick start, the minimal CI example, the AI agent skill and the versioning policy. Every public behavior is documented in `docs/{en,ja}`:

| Change | Update |
|---|---|
| A command, an option, the output or the exit codes | `commands.md` |
| A static check (new check, or what an existing one finds or skips) or the suppression comments | `static-checks.md` |
| A property of `obrussa.json`, its default or the project resolution | `configuration.md` |
| An action's steps, inputs, outputs or files | `github-actions.md` |
| The purpose of the tool, the installation, the list of commands or the exit codes | `src/Obrussa/README.md` (the NuGet README, English only) too |

nuget.org does not resolve relative links, so `src/Obrussa/README.md` uses absolute URLs to the repository.

Update the docs in the same pull request as the code. The code is the source of truth: fix the docs when they differ from it.

## Review feedback on the static checks

The checks of `obrussa check` are heuristics on syntax trees, so they can never be exact. Triage each review comment on them (from people or bots such as Copilot) before changing code:

- False positive (a correct test is reported, which fails CI): fix it and add a test for it.
- False negative (a problem is missed): do not fix it or dismiss it as a known limit on your own. Explain the missed pattern to the user, with an example and why the check misses it, and let them decide whether to accept it as a known limit or to handle it.

## Common commands

Requires the .NET SDK in `global.json`.

```bash
# Restore the local tools (dotnet-coverage, reportgenerator, dotnet-stryker)
dotnet tool restore

# Build and test (build in Debug so that coverage keeps the branches)
dotnet build Obrussa.slnx -c Debug
dotnet test -c Debug --no-build

# Run the tool from source
dotnet run --project src/Obrussa -- check
dotnet run --project src/Obrussa -- matrix

# Branch coverage (same steps as actions/coverage)
dotnet dotnet-coverage collect "dotnet test -c Debug --no-build" -f cobertura -o TestResults/coverage.cobertura.xml
dotnet reportgenerator -reports:TestResults/coverage.cobertura.xml -targetdir:TestResults/coverage "-reporttypes:TextSummary;JsonSummary;Html" "-assemblyfilters:+Obrussa;-*.Tests"
dotnet run --project src/Obrussa -- coverage TestResults/coverage/Summary.json

# Mutation testing (run in the test project directory; takes a while)
cd tests/Obrussa.Tests
dotnet dotnet-stryker -f ../../stryker-config.json --project Obrussa.csproj
cd ../..
dotnet run --project src/Obrussa -- mutation tests/Obrussa.Tests/StrykerOutput/<timestamp>/reports

# Package the tool
dotnet pack src/Obrussa -c Release -o artifacts

# Validate the Claude Code marketplace and plugin (same as the plugin job of the CI)
claude plugin validate --strict .
claude plugin validate --strict plugins/obrussa
```

## Release

Run the Prepare release workflow (`prepare-release.yml`) on main with the version (e.g. `0.2.0` or `0.2.0-preview.1`). It pushes `release/v<version>` with the version in `Directory.Build.props` and `plugins/obrussa/.claude-plugin/plugin.json`, creates a draft release and opens a pull request. Merging the pull request makes `release.yml` publish the package to NuGet, wait until nuget.org serves it (the actions install the tool from there), and publish the draft release, which creates the `v<version>` tag and moves the major tag. If the wait times out, re-run the failed job.
