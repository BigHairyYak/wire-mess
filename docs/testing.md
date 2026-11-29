# Testing

The `Tests` job in [ci-cd.md](ci-cd.md) discovers any `*Test.csproj` / `*Tests.csproj` under `app/` and runs `dotnet test` on it. While no test projects exist, the job passes with a notice — adding the first test project automatically puts tests in the merge gate with no workflow changes.

Framework: **xunit** (recommended when the first tests land — default template support in `dotnet new xunit`, first-class .NET 10 tooling). Run tests locally with:

```powershell
dotnet test app -c Release
```

## Phases

### Phase 1 — Build + lint (active now)

Covered by `build.yml`: compilation, style, analyzers, dependency vulnerability scan.

### Phase 2 — Unit tests (short term)

Pure-logic targets with no UI or WMI dependency, in a new `app/tests/WireMess.Core.Tests/WireMess.Core.Tests.csproj`:

- Hardware profile parsing (`WireMess.Core` profile loading and selection)
- Version comparison logic (`Updater` version parsing/ordering)
- Layout file serialization round-trips (`layout.json` save/load, see [layout-file.md](layout-file.md))

### Phase 3 — Integration tests (medium term)

Hardware-dependent logic behind an interface so WMI can be mocked:

- USB tree resolution with a simulated device tree (mock the `System.Management` boundary)
- Cable path validation (`--selftest`'s fixed set of proposed changes as test cases)
- Power budget calculations

The `--dump` / `--selftest` developer flags ([build.md](build.md)) already produce machine-readable JSON — feed captured dumps into tests as golden fixtures.

### Phase 4 — E2E UI tests (long term)

- `Avalonia.Headless.XUnit` for widget-level interaction
- Screenshot comparison for layout rendering, generated via the `--shot FILE [WxH] [TAB]` flag and compared against approved baselines

## Coverage

No threshold yet. When Phase 2 lands, collect coverage in the `Tests` job:

```
dotnet test /p:CollectCoverage=true /p:CoverletOutputFormat=cobertura
```

Recommended starting gate: 60% line coverage on `WireMess.Core` (the UI layer stays uncovered).

## Fixtures

Store machine-read samples in `app/tests/fixtures/` (e.g. `--dump` output, exported profiles) so integration tests never touch real hardware.
