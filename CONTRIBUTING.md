# Contributing to Modal

Thanks for helping improve Modal. This document explains how to build, test and submit changes.

<!-- SPDX-License-Identifier: AGPL-3.0-only -->

## Licence of contributions

Modal is licensed under `AGPL-3.0-only` (SPDX identifier: `AGPL-3.0-only`). By submitting a contribution you agree that
it is licensed under the same terms. Don't submit code you don't have the right to license this way.

## Building and testing

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download) or newer.

```bash
dotnet build Modal.sln
dotnet run --project src/Modal
```

Before opening a pull request:

1. Make sure `dotnet build Modal.sln` succeeds with no new warnings.
2. Run the smoke checks that touch your change, for example:
   ```bash
   dotnet run --project tests/Modal.Smoke -- security x
   dotnet run --project tests/Modal.Smoke -- install <mc> <loader>
   ```
   See the header of `tests/Modal.Smoke/Program.cs` for every command.
3. For UI changes, render every page and dialog and check them visually:
   ```bash
   dotnet run --project tools/Modal.Snapshots -- snapshots
   ```
4. If you change anything that ships, run the full build:
   `powershell -ExecutionPolicy Bypass -File build/build.ps1`
   (outputs `artifacts/ModalSetup.exe`, `artifacts/Modal-portable.zip` and `artifacts/Modal-x86_64.AppImage`).

## Code style

- Follow the style of the surrounding code and the settings in `Directory.Build.props`.
- MVVM with CommunityToolkit.Mvvm in `src/Modal`; engine code with no UI dependencies goes in `src/Modal.Core`; the
  shared theme and controls go in `src/Modal.UI`.
- Views call `AvaloniaXamlLoader.Load(this)` themselves (the Avalonia source generator is disabled). Use compiled bindings.
- Keep comments short and about why, not what.
- Use Lucide icons through `<ui:LucideIcon Kind="..." />` at the theme's single icon size.

### The 8px spacing grid

Every `Margin`, `Padding` and `Spacing` value is **0, 4 or a multiple of 8** (8, 16, 24, 32 and so on). When a value
falls halfway between two allowed values, round up. Pull requests with off-grid spacing will be asked to fix it.

## UI strings and translations

Every new or changed UI string must be added to **all 17 language files** in `src/Modal/Languages/*.tsv`.
Each line is `English<TAB>Translation`, where the English column is exactly what the app shows. Lines starting with `#`
are comments. Keep placeholders (`{0}`, `{0:n}`, `{0:t}`) intact and leave brand names (Modal, Modrinth, CurseForge,
Discord, Java, Minecraft, Fabric and so on) untranslated. If you can't translate a language, say so in the PR so it can
be filled in before merge.

## Third-party code and assets

Any third-party library, font, icon set or other asset must have a licence compatible with AGPL-3.0-only and must be
credited in `src/Modal/THIRD-PARTY-NOTICES.txt` with its name, copyright notice and licence.

## Pull request process

1. Open an issue first for large changes so the approach can be agreed.
2. Create a branch from the default branch and keep each PR focused on one change.
3. Describe what changed and why, and how you tested it. Include before/after notes for UI changes.
4. Check that the build passes, the relevant smoke checks pass, strings are in all 17 TSVs, spacing is on the grid and
   third-party notices are updated.
5. A maintainer reviews the PR; address feedback with new commits. The PR is merged once approved.

Security problems must not be reported in public issues or PRs. See [SECURITY.md](SECURITY.md).

## Respectful conduct

Be kind, patient and constructive. Critique code, not people, and assume good intent. Harassment, discrimination,
personal attacks and trolling are not tolerated in issues, pull requests or any other project space. Maintainers may
edit or remove content and restrict participation from anyone who does not follow these expectations.
