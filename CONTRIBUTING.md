# Contributing to ClearPulse

Thanks for wanting to help. This is a small project, so a short conversation in an issue before a
large pull request saves everyone time.

## Ways to help

- **Bug reports** — the [bug report form](https://github.com/IlyasZiganshn/clearpulse/issues/new?template=bug_report.yml)
  asks for the detail that makes a report actionable.
- **Translations** — the app ships English and Russian. Adding a language means a new catalogue in
  `src/ClearPulse.Infrastructure/Localization/`; the test suite enforces key parity, so a partial
  translation fails fast.
- **Safety review** — anything that widens what ClearPulse is willing to delete deserves scrutiny.
  See [SAFETY.md](docs/SAFETY.md) if you want to understand the guards before touching them.
- **Documentation and screenshots** — including translations of this README.

## Development setup

You need the .NET 10 SDK on Windows 10/11.

```powershell
dotnet restore ClearPulse.sln
dotnet build ClearPulse.sln -c Release
dotnet test tests/ClearPulse.Tests/ClearPulse.Tests.csproj -c Release
dotnet run --project src/ClearPulse.App/ClearPulse.App.csproj -c Release
```

The UI automation suite additionally needs Python 3.13 and a published build:

```powershell
pip install -r tests/e2e/requirements.txt
dotnet publish src/ClearPulse.App/ClearPulse.App.csproj -c Release -r win-x64 --self-contained -o artifacts/release/app/win-x64
$env:APP_PATH = "artifacts\release\app\win-x64\ClearPulse.exe"
python -m pytest tests/e2e/tests -q
```

## Before you open a pull request

1. `dotnet build ClearPulse.sln -c Release` — must be warning-free; CI treats warnings as errors.
2. `dotnet test` — all tests pass.
3. If you touched XAML, run the app and look at it in **both** themes and **both** languages. A
   layout that fits English often does not fit Russian; that is the most common source of clipping.
4. If you touched a cleanup path, make sure the protected-path guards still hold and that any
   registry write is still preceded by a verified backup.
5. Add a line to [CHANGELOG.md](CHANGELOG.md) under an `Unreleased` heading.

## Code conventions

Match the surrounding code. Specifically:

- MVVM with `CommunityToolkit.Mvvm`; view models in `ClearPulse.App/ViewModels`, no logic in code-behind.
- Services behind interfaces in `ClearPulse.Core`, implementations in `ClearPulse.Infrastructure`.
- User-facing strings go through the localisation catalogues — never hard-code display text in XAML.
- Nullable reference types are enabled; keep the build free of nullability warnings.
- Cancellable operations take a `CancellationToken` and report progress.

## Pull requests

Keep them focused: one change, one reason. Describe what was wrong, what you changed, and how you
verified it. Screenshots help for anything visual — before and after.

By contributing you agree that your work is licensed under the project's [MIT license](LICENSE).
