## What this changes

<!-- One or two sentences. What was wrong, or what is being added. -->

## Why

<!-- The problem this solves. Link an issue if there is one: Closes #123 -->

## How it was verified

- [ ] `dotnet build ClearPulse.sln -c Release` is warning-free
- [ ] `dotnet test` passes
- [ ] For XAML changes: checked in light **and** dark, English **and** Russian at the default window size
- [ ] For cleanup changes: protected-path guards still hold, and any registry write is preceded by a verified `.reg` backup
- [ ] [CHANGELOG.md](../CHANGELOG.md) updated

## Screenshots

<!-- Before/after for anything visual. Delete this section if it does not apply. -->
