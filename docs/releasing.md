# Releasing

Pushing a tag `vX.Y.Z` (or `vX.Y.Z-beta1`, `vX.Y.Z-RC1`) starts the
[`Release`](../.github/workflows/release.yml) workflow. It checks that `dotnet/Directory.Build.props`
declares the tag's version, builds and tests the tagged commit on .NET 8 to 11, packs `Hypapdf`
with its symbol package, installs the package into a fresh console project as a smoke test, pushes
both to nuget.org, and then creates the GitHub release for the tag, with the version's `CHANGELOG.md`
section as notes and the packages attached (marked as a pre-release for `-beta` and `-RC` tags).

| Registry | Package | How |
| --- | --- | --- |
| nuget.org | `Hypapdf` (with symbols) | Trusted Publishing, no stored API key |
| GitHub Releases | release for the tag, notes from `CHANGELOG.md`, packages attached | the workflow's `GITHUB_TOKEN` |

## Dry run

Before the first release, or after changing the workflow, run it without publishing:

```bash
gh workflow run release.yml --repo vensas/hypapdf --ref main -f dry_run=true
```

or *Actions → Release → Run workflow* on `main` with *dry run* ticked and the tag empty. It uses the
commit of `main` and the version in `Directory.Build.props`, and runs the build, the tests, the pack
and the smoke test. Nothing is published and no tag is created. (Pushing a `v*` tag always releases,
so a dry run needs no tag on purpose.)

## Publishing a release

1. Set the version in `dotnet/Directory.Build.props` (`VersionPrefix`, `MAJOR.MINOR.PATCH`) if that
   has not happened yet, and give the version's `CHANGELOG.md` entry its release date instead of
   "unreleased".
2. Push to `main` and wait for the `.NET` workflow to pass.
3. Tag that commit with a lightweight tag (no `-a`, no message) and push the tag once:

   ```bash
   git switch main && git pull --ff-only
   git tag v0.1.0
   git push origin v0.1.0
   ```

   Release tags are not annotated; the notes come from `CHANGELOG.md`. Replacing a pushed tag starts
   the Release workflow again, so check the tag before pushing it.

4. Follow *Actions → Release*.

A pre-release tag (`v0.2.0-beta1`) needs no change to `Directory.Build.props`: it keeps `0.2.0`, and
the suffix from the tag becomes the package version `0.2.0-beta1`.

A failed release is repaired by running *Actions → Release → Run workflow* with the tag. nuget.org
keeps versions it already has (`--skip-duplicate`), and an existing GitHub release is left alone.
The release notes come from the `## X.Y.Z` section of `CHANGELOG.md` at the tagged commit; the job
fails if that section is missing. Published versions are never replaced; fix a
broken release with a new version.

## One-time setup

The `nuget` job exchanges the workflow's GitHub OIDC token for a NuGet API key that is valid for one
hour, so no key is stored in GitHub. The package is built in a separate job without OIDC permission;
the publishing job only downloads and pushes it.

1. **Create the environment.** Under *Settings → Environments → New environment*, create `release`
   and limit its deployment branches and tags to the tag pattern `v*` and the branch `main` (manual
   runs start from `main`). Add required reviewers if a person should approve every release: that is
   the one setting that stops an unwanted release, since anyone with write access can push a tag.
2. **Create the Trusted Publishing policy.** Sign in to [nuget.org](https://www.nuget.org) with an
   account that is an administrator of the `vensas` organization, open the account menu →
   *Trusted Publishing* and add a policy:
   - Package owner: the `vensas` organization
   - Repository owner: `vensas`, repository: `hypapdf`
   - CI/CD provider: GitHub Actions
   - Workflow file: `release.yml`
   - Environment: `release`
3. **Set the user name.** Under *Settings → Secrets and variables → Actions → Variables*, set
   `NUGET_USER` to the nuget.org profile name (not the email address) of the account that created the
   policy.
4. **Optional: reserve the ID prefix.** Packages under a reserved prefix (`Hypapdf.*`) can only be
   published by the organization and show a verified badge; the reservation is requested from the
   nuget.org team (see
   [ID prefix reservation](https://learn.microsoft.com/nuget/nuget-org/id-prefix-reservation)).

Without `NUGET_USER` the `nuget` job fails before anything is pushed.
