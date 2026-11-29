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

- **master** → Production branch. Only the repo owner can push directly. Every merge is an automated release.
- **development** → Main development branch. All feature branches merge here first.
- **feature branches** → Forked from development for new work

## Versioning

- Tags follow format `vYYYY.MM.DD.HHmmss` (date-based for frequent releases)
- Release workflow auto-generates GitHub releases from `docs/RELEASE_TEMPLATE.md`
- Manual version bumping can switch to semantic versioning if needed

## Build Process

Run `.\build.ps1` to generate `dist\Wire Mess.exe` (self-contained, single-file executable).
