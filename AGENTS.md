# MyMDB — Agent Guidelines

Concise architecture boundaries, EMDB format invariants, conventions, and workflow rules for working on **MyMDB**. Keep this file short and high-signal; do not turn it into a file inventory or duplicate `README.md`.

## Workflow & Collaboration

- **Explain before editing**: Before implementing any change, explain the proposed approach and wait for user approval.
- **Keep `AGENTS.md` up to date**: Whenever work uncovers new EMDB format rules, adds database read/write (patching) capabilities, or changes an architectural invariant or convention, update `AGENTS.md` as part of the same task.
- **Language split**: Write code, identifiers, comments, tests, commits, and technical docs in English. Write all user-facing UI copy in neutral Spanish.
- **Brand name**: Always use `MyMDB` (uppercase `MDB`) in user-facing UI and branding.
- **Commits**: Use conventional commits (`feat(...)`, `fix(...)`, `docs(...)`, etc.).

## Architecture & Boundaries

| Project | Responsibility | Dependency Rule |
| :--- | :--- | :--- |
| `src/MyMdb.Core` | Domain `record` models, EMDB v80 parser & patchers, filtering, sync logs, Google Drive REST v3 + OAuth PKCE client | **.NET 10 BCL only** — zero UI or platform dependencies |
| `src/MyMdb.app` | Shared Avalonia 12 (`src/Directory.Build.props`) UI, MVVM (`CommunityToolkit.Mvvm`), `NavigationPage`, Spanish labels | Depends only on `MyMdb.Core` |
| `src/MyMdb.app.Desktop` | Linux Desktop entry point + loopback (`127.0.0.1`) OAuth broker | Depends on `MyMdb.app` |
| `src/MyMdb.app.Android` | Android entry point (`net10.0-android`) + Custom Tabs OAuth broker + branding/splash | Depends on `MyMdb.app` |
| `tests/MyMdb.Core.Tests` | xUnit unit, fixture, and mocked HTTP tests | Depends on `MyMdb.Core` |

## EMDB Format & Database Modification Rules

MyMDB both reads and selectively modifies `emdb.dat` (EMDB v80). Future work will expand both read coverage and write/patch support — follow these invariants strictly:

- **Encoding & sanitization**: `emdb.dat` is **UTF-16 LE** (BOM `0xFF 0xFE`) containing JSON-like records with `0x1E` (`\u001e`) field separators and `<DQ>` escaped quotes. EMDB can also emit invalid JSON backslash escapes inside strings (notably `\<DQ>` when source text had `\"`, or unescaped Windows paths); `EmdbParser.SanitizeRawJson` strips the stray `\` before `<DQ>` and escapes other invalid backslashes before deserialization.
- **TV series detection**: Determined by the `#` marker in `genres[0]` (stripped from display genres), never by `genres[4]`.
- **Genre codes (`genres[0]`)**: EMDB uses Dutch-origin single-character codes — notably `'C'` = `Animation` (*Cartoon*), `'I'` = `Family`, `'G'` = `History` (*Geschiedenis* / *Histórica*), `'K'` = `Comedy` (*Komedie*), and `'O'` = `War` (*Oorlog*).
- **TV series season count**: Derived from the first `@`-delimited segment of `genres[4]` (`<seasonsRange>@<status>@<episodeCount>`), where single values (`"01"`) count as `1`, ranges (`"01-05"`) count as `end - start + 1`, comma-separated segments sum their counts, and empty values yield `null`.
- **Voice actor cast indices (`cast[0]`)**: EMDB encodes voice actors by adding `9_999_999` to the 0-based `actors` array index (`rawIndex >= 9_999_999` → `rawIndex - 9_999_999`); regular actors use the raw 0-based index directly.
- **Evidence before parser changes**: Never guess undocumented EMDB fields or bit flags. Verify every new field against real fixtures (`tests/MyMdb.Core.Tests/Fixtures/emdb.dat`) and/or EMDB UI evidence, add unit + fixture tests, and record the verified rule in this section.
- **Surgical patching only (never full re-serialization)**: When modifying `emdb.dat`, never re-serialize the entire file from domain models (doing so risks dropping unknown EMDB fields or breaking EMDB desktop compatibility). Follow the `EmdbWatchedPatcher` pattern:
  1. Locate exact target spans in the UTF-16 LE text and apply minimal right-to-left slice replacements.
  2. Preserve the UTF-16 LE BOM (`0xFF 0xFE`).
  3. Run an in-memory round-trip verification with `EmdbParser.Parse(...)` asserting the mutated entry exists and matches the expected state before returning bytes or uploading.
  4. Never upload unverified bytes to Google Drive; keep remote sync/backup safeguards intact.

## Security & Credentials

- **Never commit secrets or personal data**: OAuth client files, tokens, and personal caches/databases must stay out of Git.
- **Local paths (Linux)**: `~/.config/MyMDB/` (OAuth client JSONs), `~/.local/share/MyMDB/` (saved OAuth token), `~/.cache/MyMDB/` (disk cache). On Android, tokens and cache use app-private `FilesDir` / `CacheDir`.
- **Path safety**: Preserve path-traversal checks in local/Drive cache resolution.

## UI & UX Conventions

- **Explicit search**: Keep button-triggered search (plus `Enter`), not live search-as-you-type, to avoid input lag on mobile.
- **Mobile-first layout**: Keep pagination (`PageSize = 21` for 3-column poster grid) and decoded image sizes lightweight; account for Android soft keyboard insets (`SoftInput.AdjustResize` / `InputPane.OccludedRect`) in modals.
- **Spanish UI**: Keep user-facing labels in neutral Spanish (`MyMdb.app/Services/SpanishLabels.cs` and AXAML views).

## Verification Commands

```bash
# Run unit, fixture, and mocked Drive tests
dotnet test

# Run Linux Desktop app
dotnet run --project src/MyMdb.app.Desktop

# Build and deploy to a connected Android device via adb
dotnet build src/MyMdb.app.Android/MyMdb.app.Android.csproj -t:Run
```
