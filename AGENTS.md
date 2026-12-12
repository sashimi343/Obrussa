# AGENTS.md

## Project overview

Obrussa is a set of tools that measure the quality of .NET + xUnit tests and fail CI when it falls short of the thresholds. It provides:

- A dotnet tool (`Sashimi343.Obrussa`, command `obrussa`) with the subcommands `check` (static checks of tests), `coverage` (per-project branch coverage), `mutation` (per-project Stryker.NET mutation score) and `matrix` (prints the projects and their settings as JSON)
- Composite GitHub Actions that run these checks in CI
- An AI agent skill (`skills/dotnet-test-quality`) that guides improving test quality

Exit codes of the tool: 0 passed, 1 failed, 2 invalid usage or input. See [README.md](README.md) for the details of the commands and `obrussa.json`.

The repository tests itself with its own tool and actions (see `.github/workflows/ci.yml`).

## Directory structure

```
.
├── src/Obrussa/              # The dotnet tool (CLI)
│   ├── Program.cs, Cli.cs    # Entry point and argument handling
│   ├── ObrussaConfig.cs      # obrussa.json loading
│   ├── StaticCheck.cs        # obrussa check
│   ├── CoverageCheck.cs      # obrussa coverage
│   ├── MutationSummary.cs    # obrussa mutation
│   └── Matrix.cs             # obrussa matrix
├── tests/Obrussa.Tests/      # xUnit tests of the tool
├── actions/                  # Composite GitHub Actions (coverage, mutation, static-check)
├── skills/dotnet-test-quality/  # AI agent skill (SKILL.md, references/, scripts/)
├── .github/workflows/ci.yml  # CI: actionlint, test quality, mutation testing
├── Obrussa.slnx              # Solution
├── Directory.Build.props     # Shared MSBuild properties
├── Directory.Packages.props  # Central package versions
├── dotnet-tools.json         # Local tools: dotnet-coverage, reportgenerator, dotnet-stryker
├── global.json               # .NET SDK version and test runner (Microsoft.Testing.Platform)
├── stryker-config.json       # Stryker.NET settings
├── README.md / README.ja.md  # Documentation (English / Japanese)
```

## Language policy

- Documentation such as the README: write both English (`README.md`) and Japanese (`README.ja.md`), and keep them in sync when changing either.
- Conversation with the user (chat, etc.): use the user's native language.
- Everything else (code comments, commit messages, PR titles and descriptions, etc.): English.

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
```
