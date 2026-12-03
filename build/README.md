# FormCraft build

[`build.cs`](../build.cs) builds, tests, packs and publishes FormCraft with
[Isotope](https://github.com/Atypical-Consulting/Isotope). It does **not** decide *when* to release and
it does **not** generate the changelog: [release-please](https://github.com/googleapis/release-please)
owns both. See [CONTRIBUTING.md](../CONTRIBUTING.md#release-process) for the release flow.

## Prerequisites

- .NET 11 SDK (pinned in `global.json`), plus the .NET 10 runtime for the `net10.0` tests
- Git with **full history**: MinVer derives the version from tags (`fetch-depth: 0` in CI)

## Quick start

```bash
dotnet run build.cs              # list the targets
dotnet run build.cs -- test      # restore, build, test
dotnet run build.cs -- pack      # the same, then the packages
dotnet run build.cs -- test --configuration Debug
```

The configuration is `Release` unless you say otherwise.

## Targets

| Target | What it does |
|---|---|
| `restore`, `compile` | `dotnet restore`, then `dotnet build` on the solution |
| `format` | fails when the code does not match `.editorconfig`; changes nothing |
| `test` | runs each test project on each framework it targets. Every run writes its TRX and HTML reports in `test-results/<project>/<framework>/`, and the target fails if one is missing |
| `pack` | after `test`, writes the three packages and their symbols in `artifacts/`, emptied first |
| `publish` | after `pack`, sends the packages to nuget.org. Fails without `NUGET_API_KEY` or without a version tag on the current commit. Only `release-please.yml` runs it |

To remove build output, use `dotnet clean`.

## Versioning

Versions come from [MinVer](https://github.com/adamralph/minver), which reads the nearest `v*` git
tag (`MinVerTagPrefix=v` in `Directory.Build.props`). No file in the repository records the version,
and `pack` deliberately passes no `/p:Version` — MinVer's targets would override it anyway.

Between releases you get height-based pre-release versions such as `3.1.1-preview.4`.

The `vX.Y.Z` tag itself is created by release-please when the release PR is merged. That is also why
`release-please-config.json` sets `include-component-in-tag: false`: a component tag
(`formcraft-v3.2.0`) would not match `MinVerTagPrefix=v`, MinVer would find no tag at all, and both
packages would pack as `0.0.0-alpha.0.N`.

## Changelog

`CHANGELOG.md` is generated and owned by release-please, in the standing release PR. **Nothing in
this build generates it** — the former `GenerateChangelog` target, `cliff.toml` and the git-cliff
dependency were removed, because a second generator would rewrite the file out from under the open
release PR.

The root file is the only copy. `FormCraft.csproj` packs it **by link**
(`<None Include="../CHANGELOG.md" Pack="true" PackagePath="\" />`), so what ships in the package *is*
the root file and cannot lag behind it. Until #222 `Pack` copied it into `FormCraft/` and
`FormCraft.ForMudBlazor/`, which made two **git-tracked** files build outputs — stale after every
release until someone ran the old `Pack`, and then showing up in `git status` as two modified files nobody
edited. `FormCraft.ForMudBlazor`'s copy was packed by nothing at all. Both are gone.

Only the `FormCraft` package carries a changelog; `FormCraft.ForMudBlazor` never did.

Do not hand-edit `CHANGELOG.md`. Your PR title is the changelog entry.

## GitHub Actions

| Workflow | Trigger | What it does |
|---|---|---|
| `ci.yml` | push / PR | `format`, then `test` |
| `continuous.yml` | push to `main`/`dev`, PRs | `pack`. **Never publishes** |
| `release-please.yml` | push to `dev`, `workflow_dispatch` | keeps the release PR open; on merge, tags the release and runs `publish` in the same run, with Trusted Publishing. A run that creates no release runs `pack` instead |
| `pr-title-lint.yml` | `pull_request` | rejects a PR title that is not a Conventional Commit |

The publish lives inside `release-please.yml` by necessity: release-please creates the tag with
`GITHUB_TOKEN`, and GitHub does not fire `on: push: tags` for events created by that token, so a
tag-triggered publish workflow would silently never run.

## Environment variables

- `NUGET_API_KEY`: needed only by `publish`. In CI it is **not** a stored secret: `release-please.yml`
  gets a key valid about an hour from NuGet
  [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing).
- `NUGET_USER`: repository secret holding the nuget.org profile name, used by the login step.

## Troubleshooting

1. **Packages version as `0.0.0-alpha…`** — MinVer found no tag. Check out the tag itself and fetch
   full history (`fetch-depth: 0`); a shallow clone has no tags.
2. **Version detection** — tags must follow the `v*` pattern (e.g. `v1.0.0`).
3. **A build warning fails the build** — that is deliberate: `Directory.Build.props` sets
   `TreatWarningsAsErrors=true`. Fix the warning rather than relaxing the setting.
