# Obrussa

Obrussa provides reusable parts that keep the quality of .NET + xUnit unit tests from slipping.
Coding with AI agents often produces unit tests in bulk that pass but verify little. This tool fails CI when the tests fall short of your thresholds: it runs static checks of the tests (tests without assertions, assertions that only check a mock's setup, and more) and checks the branch coverage and the mutation score (Stryker.NET) of each project.

## Usage

Requires the .NET 10 SDK or later.

```bash
dotnet tool install Sashimi343.Obrussa
dotnet obrussa check
```

| Command | What it does |
|---|---|
| `obrussa check` | Static checks of the xUnit tests (no build needed) |
| `obrussa coverage <Summary.json>` | Compares the branch coverage of each project with its threshold |
| `obrussa mutation <report or directory>...` | Compares the mutation score of each project with its threshold |
| `obrussa matrix` | Prints the projects and their settings as JSON |

Exit codes: 0 passed, 1 failed, 2 invalid usage or input.

## Documentation

See the [repository README](https://github.com/sashimi343/Obrussa#readme) for the quick start, the GitHub Actions and the AI agent skill, and the [documentation](https://github.com/sashimi343/Obrussa/tree/main/docs/en) for the details of the commands, the static checks and `obrussa.json`.
