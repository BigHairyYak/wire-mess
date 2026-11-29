# Wire Mess Development Process

## Documentation Location

The `docs/` folder contains all project documentation. When working on features:

1. **New features** → Create a doc file in `docs/` first
2. **Modifications** → Reference existing docs in `docs/` before making changes
3. Docs should never block development, but should always be consulted first

## File Creation Authority

I may create or update documentation files in `docs/` and `.kilo/` without asking permission. Permission is only required for:

- Critical changes to code functionality
- System-level configuration updates
- Changes to build scripts or CI/CD workflows

## Branch Strategy

- **master** → Production branch. Only the repo owner can push directly. Releases happen by pushing a `v*` tag on master, not on merge.
- **development** → Main development branch. All feature branches merge here first.
- **feature branches** → Forked from development for new work

**Rule: ANY new change must be made in a feature branch off `development` — no direct commits to `development` or `master`, including docs, guidelines, and config changes.**

## Versioning

- Releases use numbered tags: `vMAJOR.MINOR.PATCH` (e.g. `v0.1.0`)
- To release: merge to master, then `git tag v0.1.0 && git push origin v0.1.0` — the workflow builds and publishes from the tag
- Release workflow generates GitHub releases from `docs/RELEASE_TEMPLATE.md`

## Build Process

Run `.\build.ps1` to generate `dist\Wire Mess.exe` (self-contained, single-file executable).
