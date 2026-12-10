# CI/CD

Three GitHub Actions workflows cover validation, release, and versioning. CI builds run on all three shipping platforms; everything else runs on `windows-latest` except the auto-version job (git-only, runs on `ubuntu-latest`).

```
feature/*  ──PR──▶  development  ──PR──▶  master  ──push──▶  auto-version.yml ──tag vX.Y.Z──▶  release.yml
                    (build.yml runs)                                                 (Build Release, GitHub Release + 4 assets)
```

## `build.yml` — CI for every change

**Triggers:** PRs targeting `development` or `master`; pushes to `development` or any `feature/**` branch.

| Job | What it runs | Fails when |
| --- | --- | --- |
| `Build (windows/ubuntu/macos-latest)` | `dotnet build app -c Release` on each OS the app ships on | Compilation errors |
| `Lint` | `dotnet format style app --verify-no-changes --severity error` and `dotnet format analyzers app --verify-no-changes --severity error` | Style or analyzer violations |
| `Tests` | `dotnet test` on every `*Test.csproj` under `app/` | Test failures. Passes with a notice while no test projects exist (see [testing.md](testing.md)) |
| `Security` | `dotnet list app package --vulnerable --include-transitive` | A dependency with a known advisory |

Run the same checks locally before pushing:

```powershell
dotnet build app -c Release
dotnet format style app --verify-no-changes --severity error
dotnet format analyzers app --verify-no-changes --severity error
dotnet test app
dotnet list app package --vulnerable --include-transitive
```

The whitespace formatter (`dotnet format whitespace`) is deliberately **not** enforced: the codebase uses intentional compact formatting (aligned switch arms, chained field declarations) that the default whitespace rules reject. `style` and `analyzers` catch real problems without reformatting working code.

The `Security` job replaces the plan's `dotnet nuget verify` + `depscan` idea: package signature verification doesn't apply (we consume unsigned nuget.org packages) and `depscan` would add a third-party tool. The built-in `--vulnerable` scan checks every transitive dependency against the GitHub advisory database with no extra setup.

## `auto-version.yml` — tag each master merge

**Trigger:** push to `master` (a merged PR is a push).

Logic, per merge:

1. If HEAD already has a `v*` tag, or there are no commits since the last tag → do nothing (this is the manual-tag escape hatch).
2. Otherwise classify all commit messages since `git describe --tags --abbrev=0`:
   - `BREAKING CHANGE:` footer/prefix, or `type!:` (e.g. `feat!:`) → **MAJOR**
   - `feat:` / `feat(scope):` (and no breaking) → **MINOR**
   - anything else → **PATCH** (default)
3. Bump the last tag (`v0.0.0` if none), create an annotated tag, push it.
4. The tag push triggers `release.yml`.

**Override examples:**

| Want | Commit message (on master) |
| --- | --- |
| MAJOR | `feat!: drop the legacy layout format` |
| MINOR | `feat(power): per-port budget editor` |
| PATCH | `fix: null ref on empty profile` (or any message) |
| Exact version | Tag HEAD yourself: `git tag v0.2.0 && git push origin v0.2.0` |
| No release | Squash the merge so master gets a commit already carrying a tag, or just tag it |

**Required repo secret — `AUTO_VERSION_TOKEN`:** GitHub blocks workflow runs triggered by events created with the default `GITHUB_TOKEN`, so a tag pushed by `auto-version.yml` with `GITHUB_TOKEN` will *not* start `release.yml`. Create a fine-grained PAT (scope: this repo, Contents: Read and write), store it as the repository secret `AUTO_VERSION_TOKEN`, and the tag push chains through. Without the secret the tag is still created (with a workflow warning) but you must re-run the release workflow manually.

## `release.yml` — tag-triggered release

**Trigger:** push of a tag matching `v*` — `vMAJOR.MINOR.PATCH`, optionally with a prerelease suffix (`v0.2.0-beta.1`, which marks the GitHub Release as a prerelease).

Four build jobs produce the assets the updater expects (docs/updates.md), each smoke-tested headless with `--dump` first:

| Job | Runner | Artifact |
| --- | --- | --- |
| `Windows x64` | `windows-latest` | `Wire Mess.exe` |
| `Linux x64` | `ubuntu-latest` | `WireMess-linux-x64.tar.gz` |
| `macOS arm64` / `macOS x64` | `macos-latest` | `WireMess-macos-arm64.zip` / `WireMess-macos-x64.zip` |

A `version` job validates the tag first and its `needs:` gate stops the builds on a bad tag. The `release` job collects the four artifacts and publishes them with notes from `docs/RELEASE_TEMPLATE.md`.

**Optional macOS signing secrets:** without them the mac assets are ad-hoc signed only (Gatekeeper warns; `xattr -d com.apple.quarantine` or right-click-Open silences it). With all of `APPLE_CERT_P12` (base64 Developer ID certificate), `APPLE_CERT_PASSWORD`, `APPLE_SIGNING_IDENTITY` (e.g. `Developer ID Application: Name (TEAMID)`), `APPLE_API_KEY_P8` (base64 App Store Connect API key), `APPLE_API_KEY_ID` and `APPLE_API_ISSUER`, the mac jobs re-sign with the Developer ID under hardened runtime, notarize with `notarytool`, staple, and re-zip. The signing steps are skipped (`if: env.APPLE_CERT_P12 != ''`) when no cert exists, so releases keep working before the Apple Developer account is wired up.

## Prerelease builds

`.\build.ps1 -Version v0.2.0 -Prerelease beta.1` stamps `0.2.0-beta.1`; a `v0.2.0-beta.1` tag releases all four assets marked as a GitHub prerelease. `UpdateRules.IsNewer` can't order prerelease tags, so a prerelease release is never offered to anyone as an update, and a prerelease build itself always sees the latest stable as newer — distribute prereleases by link, not through the updater.

## Branch protection (set once, in the repo's GitHub settings)

Branch protection can't be committed to the repo, so configure it manually (Settings → Branches → Branch protection rules) or via the API:

```powershell
# Requires gh CLI: https://cli.github.com
gh api -X PUT "repos/BigHairyYak/wire-mess/branches/development/protection" `
  -H "Accept: application/vnd.github+json" `
  --input protection.json
```

with `protection.json`:

```json
{
  "required_status_checks": {
    "strict": true,
    "contexts": [
      "Build (windows-latest)",
      "Build (ubuntu-latest)",
      "Build (macos-latest)",
      "Lint",
      "Tests",
      "Security"
    ]
  },
  "required_pull_request_reviews": { "required_approving_review_count": 1 },
  "enforce_admins": false,
  "restrict_pushes": true,
  "restrict_deletions": true,
  "allow_force_pushes": false
}
```

Apply the same rule to `master` (drop `Tests` from `contexts` until test projects exist, if you want the rule to be satisfiable now — the job passes with a notice either way, so keeping it is fine). This enforces the policy in [../.kilo/AGENTS.md](../.kilo/AGENTS.md): PR required, no direct pushes, no force-push, and merges blocked while any `build.yml` job fails.

Linear history (`required_linear_history: true`) is optional; add it to the JSON if wanted.

## Failure modes

| Failure | What to do |
| --- | --- |
| `Security` fails | Update the flagged package to a patched version, or document a waiver and pin knowingly |
| Auto-version tag collides | The job fails and says so; delete the stale tag (`git push origin :vX.Y.Z`) or push your own tag for HEAD |
| Tag pushed but no release | `AUTO_VERSION_TOKEN` missing — push the tag yourself or re-run `release.yml` from a tagged commit |
| Test flakiness | Fix or quarantine; don't re-run blindly |
